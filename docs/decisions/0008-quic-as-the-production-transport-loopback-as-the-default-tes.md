# ADR-008: QUIC as the production transport, loopback as the default test transport

**Status:** superseded · 2026-10-23

> Superseded by ADR-063. QUIC has been removed.

`CryBits.Net` defines transport and session-channel interfaces. Production uses
`System.Net.Quic`; tests, offline play, and the deterministic harness use
`LoopbackTransport`. A LiteNetLib adapter may be added behind the same interface
for environments where QUIC is unavailable.

**Why:** TLS 1.3, congestion control, multiplexed streams, and datagrams without
custom reliability code. The interface keeps the engine testable.
