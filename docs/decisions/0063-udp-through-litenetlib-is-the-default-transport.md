# ADR-063: UDP through LiteNetLib is the default transport

**Status:** accepted · 2026-12-22

**Replaces:** ADR-008, ADR-039

> QUIC is removed and UDP is in use. The login endpoint, connect tokens and encryption are not
> built yet.

LiteNetLib is the production transport, behind the existing `ISessionChannel`
interface. Loopback stays for tests and single-process play. Login happens over
TLS and issues a short-lived connect token that carries the session keys.

**Why.** `System.Net.Quic` exposes no datagrams, so snapshots suffer head-of-line
blocking. It needs a manually installed native library on Linux and does not run
on the maintainer's Mac, where all 32 QUIC tests are skipped.

**Consequences.**
- LiteNetLib does not encrypt. Its bundled `XorEncryptLayer` is obfuscation and
  must not be used. Game packets need authenticated encryption with replay
  protection, modelled on the netcode connect-token design and reviewed before
  any public server.
- Unreliable packets cannot exceed the MTU, so snapshots must be packet-sized
  (ADR-075).
- The ban on LiteNetLib becomes "only inside the networking project".
