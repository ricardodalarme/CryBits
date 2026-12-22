# ADR-069: A faulted zone restarts

**Status:** proposed · 2026-12-22

**Replaces:** the "resume on the next tick" behaviour in ADR-055

When a system throws, the zone stops. Its players return to their last good
snapshot, and the zone is rebuilt from content.

**Why.** `ServerTickPipeline` clears buffers and invalidates the journal, but does
not undo component writes already made. The next tick continues from a
half-applied state, which in trades or loot can duplicate or destroy items.

**Alternatives.** Copying the world each tick costs memory and time on every tick
to handle a rare bug. Stopping the whole server punishes unaffected zones.

**Consequences.** Players may lose the time since their last snapshot. Repeated
faults keep the zone closed and raise an alert.
