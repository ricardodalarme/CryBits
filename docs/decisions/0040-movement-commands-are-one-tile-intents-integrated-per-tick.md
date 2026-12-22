# ADR-040: Movement commands are one-tile intents integrated per tick

**Status:** superseded by [ADR-078](0078-characters-move-freely.md) · 2026-12-22

A `MoveCommand` requests one adjacent tile. The authoritative simulation
integrates the step over multiple ticks at `SpeedUnitsPerTick` (W3-C), updating
`Position.World` each tick and `Position.Tile` on arrival. It is not an
instantaneous teleport per command.

Client prediction follows the same rule:

- Store `(Position, Movement)` for the local player, not just a position.
- Advance `MovementKernel.Advance` once per authoritative tick, not once per
  queued command.
- Seed the in-flight step from the replicated `Movement` component (protocol id
  2), which snapshots must therefore carry for predicted entities.
- On ack, reset to the authoritative `Position` + `Movement` at
  `AckInputSequence` and replay unacked commands tick by tick.
- A prediction correction is visual only; the simulated state is reset.

`MovementSnapshot` omitting `Destination`/`SpeedUnitsPerTick` remains valid:
speed comes from `GameRules` and the destination from direction + tile.
