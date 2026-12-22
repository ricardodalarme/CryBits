# ADR-016: Scheduler cadence is `TickCadence`, not `TickRate`

**Status:** accepted · 2026-10-23

`TickRate` is the world frequency in hertz. Per-system scheduling metadata
(`EveryTick`, `EveryN`) is a separate concept named `TickCadence` (or
`ScheduleRate`) in `Simulation.Scheduling`. Do not overload `TickRate` with
system cadence; the two evolve independently.
