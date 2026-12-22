# ADR-055: Tick faults degrade health; they do not falsify "running"

**Status:** accepted · 2026-10-24 (entry conditions for W7-E/W7-F/W7-I)

A recoverable per-zone tick fault is an abort-and-resume event, not a dead
server. `ServerRuntimeStatus.IsRunning`/`Accepting` describe the listener and
session loops; tick faults are exposed separately (`TickFaults`, faulted-tick
count) and drive `Degraded`, never `Unhealthy` by themselves. A thrown pipeline
invariant failure may latch unhealthy.

Related entry conditions:
- Register the gameplay decoder so it actually replaces the unbound placeholder
  (resolve non-unbound explicitly or use Replace); `TryAddSingleton` after an
  `TryAddEnumerable` placeholder silently keeps the unbound decoder.
- `ISnapshotService.HasBaseline` means "the zone committed a journal frame for
  at least one tick"; W7-F must either replace it with a real built baseline or
  reword the interface before replication depends on it.
- W4-L harness: add a `PlayerProfile.Name` hash-sensitivity test and a
  throwing-action abort/recovery test; add the missing replay-config fields
  (ground-item despawn ticks, party/trade id seeds) before W10-B freezes a
  corpus.
