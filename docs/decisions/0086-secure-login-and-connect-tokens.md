# ADR-086: Login uses TLS 1.3 and game traffic uses connect-token keys

**Status:** accepted · 2026-12-22

Login, sign-up, recovery and password actions run on a separate in-process TCP login
endpoint over TLS 1.3. It issues a short-lived, single-use connect token bound to the
canonical client address. The game connection starts by presenting that token; both sides
derive per-direction AES-256-GCM keys with HKDF-SHA256 from the token root keys, a fresh
client salt and a fresh server nonce. `LoginResult` carries the token and both 32-byte root
keys only inside TLS, with exact field order, bounded lengths and redacted `ToString`.
Payloads are encrypted at the transport payload boundary with an atomically reserved counter
nonce and a 512-frame replay window, then reconnect before key limits. Only .NET `AesGcm`
and HKDF are used. The full design, byte layouts and threat table are in
[security.md](../architecture/security.md); it follows netcode 1.03 and records every
difference.

**Certificate decision.** The certificate mode is an explicit option, `Ca` or `Pinned`, and
both are supported. A server with a domain uses a CA-issued certificate and normal OS
validation plus leaf checks. A small server without one uses `Pinned`: it generates an
ECDSA P-256 self-signed certificate with owner-only key permissions, prints its SHA-256
fingerprint, and players enter that fingerprint once for that exact `host:loginport`. The
client compares the leaf DER SHA-256 in constant time, rejects before sending request
bytes, checks validity/EKU/key usage, disables or verifies away resumption/tickets/0-RTT,
and never trusts a first certificate silently (no TOFU). When `Mode` is omitted, validation
resolves `Ca` if a certificate is configured, otherwise `Pinned`; `Ca` never falls back to
a generated certificate. This decision was confirmed by the owner in
`.work/notes/owner-decisions.md`.

**Token key lifecycle.** The login endpoint and game listener share one process and one
in-memory token key ring; there is no remote login service or shared key file. Every server
start or restart generates a fresh token key and keeps no previous key, so old tokens fail
decryption and the restart floor is defense in depth. Only an in-process operator rotation
retains the immediately previous key, in memory, for at most `MaxConnectTokenLifetime`, then
zeroes it. Each token's private part is encrypted with a per-token key derived from the
token key and the token nonce/id, never with the long-lived key directly under a random
nonce.

**Why.** LiteNetLib does not encrypt. Today passwords and recovery messages cross UDP in
plain text, and game packets can be read or forged. Reusing the existing account, Argon2 and
recovery services behind TLS keeps passwords out of the game connection, and the netcode
token model gives a single-use, address-bound admission without inventing crypto.

**Costs.** Players on a pinned server must compare one fingerprint and update it if the
certificate changes. The login listener adds TLS/rate-limit work and operations. LiteNetLib
headers and traffic timing stay visible because encryption wraps payloads rather than the
datagram. Version 1 has no mid-session roaming, no in-band rekey, no separate login service
and no multi-server token failover; reconnect logs in again. Implementation lands in E05-03
and the E16 updates.
