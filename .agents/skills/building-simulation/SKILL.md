---
name: building-simulation
description: Builds deterministic server-side game rules with the CryBits ECS, covering systems, components, free movement, combat, NPCs, zones, state hashes and replays. Use when changing src/CryBits.Simulation*, src/CryBits.Gameplay*, a tick system, movement, collision, combat, AI or spawning.
---

# Building the simulation

Read `website/src/content/docs/architecture/server.md` and the Movement and Combat parts of
`website/src/content/docs/architecture/gameplay.md`. API examples are in the `writing-engine-code` skill.

## Rules that break the game when ignored

1. Integers only. Multiply before dividing, use `long` for products, and decide how to round.
2. No wall clock, `Random`, `Guid.NewGuid` or `EntityKey.New` inside a tick. Spawns use
   `DeterministicEntityKeys` and `World.Create(key)`.
3. Iterate in a stable order. Break ties by handle index, never by dictionary order or
   `EntityKey` ([ADR-049](../../../docs/decisions/0049-runtime-tie-breaks-use-handle-index-never-entitykey-order.md)).
4. Declare every read and write. The world changes only through `World`.
5. No reference to protocol, networking, databases, files or rendering.
6. Never trust a command: check owner, alive, range, visibility, cooldown and slot bounds.

## Free movement

[ADR-078](../../../docs/decisions/0078-characters-move-freely.md): 1,024 units per tile, one
input per tick, one axis at a time so characters slide along walls. Client, server, NPCs and
event routes call the same kernel. Characters pass through each other. The tile grid is for
painting and path finding. Do not extend the old one-tile step code.

Test corners, exact edges, negative coordinates, the largest speed, one-tile gaps, and doors
that close on a character.

## Combat

Reach and shape come from content. Wind-up, hit and recovery are counted in ticks. The
server's position decides a hit. Animations follow these times.

## Adding a system

1. Write the scenario with `HarnessScenarioBuilder` and assert the outcome and `FinalHash`
   equality of two runs.
2. Add components, then the system with its declared reads, writes and order.
3. Emit events for everything a player should see or hear.
4. Measure it with many entities. Stay inside the budget from E09-03.

No state hash is checked in. Tests compare two runs, a second process, and in CI the
operating systems with each other. Behaviour is proven by behaviour tests, not by a hash.
