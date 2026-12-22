# ADR-039: Production snapshots ride a reliable ordered stream with coalescing

**Status:** superseded · 2026-10-23

> Superseded by ADR-063: QUIC has been removed. Snapshots still travel reliable and ordered
> over UDP until ADR-075 lands.

`System.Net.Quic` in .NET 11 RC2 exposes no datagram surface (verified against
the reference pack: zero datagram members on `QuicConnection` and
`QuicListener`). Unreliable snapshot datagrams are therefore unavailable on the
production transport; the spec cannot be met as written.

Decision:

1. `ChannelKind.Snapshots` uses `DeliveryMode.ReliableOrdered` on QUIC. The
   transport exposes `SupportsUnreliableSnapshots` (capability record) so the
   composition root fails fast or degrades explicitly.
2. The sending session coalesces snapshots: at most one pending snapshot per
   session, newest replaces older. A slow client receives fewer snapshots, never
   a backlog. This is the bandwidth policy W5-D already anticipated.
3. Staleness is handled above the transport: `snapshot_seq`, `baseline_seq`,
   `ack_input_seq`, supersession, and keyframe recovery (W5-D/W8-A).
4. Head-of-line blocking is accepted. One lost packet delays later snapshots by
   an RTT; this is a deliberate trade-off, not an oversight.
5. QUIC exposes no public RTT/jitter statistics. `ConnectionMetrics`
   `RoundTripMilliseconds`/`JitterMilliseconds` stay 0 on QUIC. RTT for
   bandwidth/interest policy comes from an application-level ping/ack control
   message (W5-C/W7-D), never from synthesized transport numbers.
6. A future raw-UDP or MsQuic-interop transport can restore unreliable
   snapshots behind the same capability flag without changing the protocol.
