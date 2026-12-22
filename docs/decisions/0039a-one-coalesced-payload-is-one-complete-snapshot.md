# ADR-039a: One coalesced payload is one complete snapshot

**Status:** superseded · 2026-10-23

> Superseded by ADR-063: QUIC has been removed. One payload is still one complete snapshot
> until ADR-075 lands.

The QUIC snapshot lane coalesces at the transport-payload boundary: a newer
`SendAsync` replaces the pending payload wholesale. Therefore a single payload
must be one complete encoded snapshot. Do **not** use
`SnapshotFragmenter`/`SnapshotReassembler` over this lane — fragment *n* would
replace fragment *n-1* and the receiver would never reassemble a set.

- Send the encoded snapshot (bounded by the snapshot size limit, well inside
  the 1 MiB stream cap) and decode it with `SnapshotCodec.Read`.
- The fragment/reassembly path remains valid for a future datagram transport
  behind `SupportsUnreliableSnapshots`.
- W7-F owns this rule and must add a test that a maximum-size snapshot is sent
  as one payload and decoded by the peer.
- W5-D's `Keyframe` flag still applies; a keyframe is likewise one payload.

Snapshot delivery guarantees on QUIC: reliable, ordered, coalesced, no
backlog. Staleness is handled by `snapshot_seq`/`baseline_seq` supersession.
