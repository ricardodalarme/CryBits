# ADR-075: Snapshots fit one packet and are prioritised

**Status:** accepted · 2026-12-22

**Replaces:** ADR-039a once QUIC is removed

Each snapshot fits one UDP packet, with a target of 1,100 bytes of payload. When
changes do not fit, the server sends the most important entities first and the
rest accumulate priority.

**Why.** The current budget is 24 KiB, or 8 KiB for slow clients. Split over UDP,
losing any fragment loses the whole snapshot.

**Consequences.** Baselines become per entity rather than per snapshot. The first
view of a map uses the reliable channel. Snapshot rate becomes separate from tick
rate and is chosen by measurement; both are 30 Hz today.
