# ADR-029: Movement arrival is revalidated by the system, not the kernel

**Status:** accepted · 2026-10-23

`MovementKernel.Start` validates occupancy only when a step begins. Two movers
can therefore target the same tile and both complete. W4-G owns a per-zone
destination claim table: claim on `Start`, release on completion/cancel, and
revalidate on the completing tick. A conflict pauses or bumps the mover and
emits a rejection/diagnostic. Duplicate occupancy remains an invariant failure
in `ZoneSpatialIndex`.
