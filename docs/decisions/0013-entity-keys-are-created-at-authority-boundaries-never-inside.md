# ADR-013: Entity keys are created at authority boundaries, never inside a tick

**Status:** accepted · 2026-10-23

`EntityKey.New()` uses UUIDv7, which embeds wall-clock time and randomness. It is
allowed only when an external entity enters the authority boundary (login,
character creation, admin spawn, editor preview). Simulation-created entities
(NPCs, ground items, effects) receive a deterministic key derived from
`(WorldSeed, ZoneId, Tick, spawn index)` and passed explicitly to `World.Create`.

`EntityKey` ordering is never used as a deterministic tiebreaker, iteration
order, or state-hash input ordering. Use `EntityHandle` ascending index for
deterministic iteration.
