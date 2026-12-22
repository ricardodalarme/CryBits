# ADR-032: Aborted ticks are never valid baselines

**Status:** accepted · 2026-10-23

`ZoneState.AbortTick` invalidates the journal through the aborted tick. A
snapshot, keyframe, or join baseline must never be stamped with a tick that has
no journal frame; use the next tick. Consumers with a pre-abort baseline get
`TryGetSince == false` and must request a keyframe. `InvalidateThrough` keeps a
monotonic invalid-through bound; frame clearing is not idempotent even though
the bounds are.
