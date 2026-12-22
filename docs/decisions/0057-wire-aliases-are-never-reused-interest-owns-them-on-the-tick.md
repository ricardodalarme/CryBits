# ADR-057: Wire aliases are never reused; interest owns them on the tick

**Status:** accepted · 2026-10-24

A `WireEntityId` is issued monotonically for the session's lifetime and retired
on release; it is never reassigned. Reuse cannot be represented in a W5-D delta
(a spawn rebinding a live alias is `ConflictingAlias`, and a coalesced delta
would lose the despawn), so reuse would force a keyframe with no signal.

Consequences and ownership:
- Alias capacity is a lifetime budget; exhaustion surfaces unaliased entities
  (metered) and W7-F must define the operational response.
- `Sessions/ObserverState` holds session facts only (zone, ack watermarks,
  RTT/jitter, bandwidth). `Interest/ObserverInterest` owns visible chunks and
  aliases on the tick thread; `InterestManager.SyncFrom` is the one-way handoff
  at tick start.
- A zone change clears both acks, slow-client state, and aliases, and sets
  `RequiresKeyframe`; W7-F clears it after sending.
- Party visibility is keyed by `EntityKey`, resolved inside the observer's zone
  (ADR-053); foreign-zone handles never widen visibility.
- `Entered`/`Left` are a one-shot diff; W7-F owns pending spawns/despawns and
  must unregister observers on disconnect.
