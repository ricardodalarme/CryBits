# ADR-086: Login uses TLS 1.3 and game traffic uses connect-token keys

**Status:** proposed · 2026-12-22

Login, sign-up, recovery and password actions run on a separate TCP login endpoint over
TLS 1.3. It issues a short-lived, single-use connect token bound to the client's address.
The game connection starts by presenting that token; both sides derive per-direction
AES-256-GCM keys with HKDF-SHA256 from the token, a fresh client salt and a fresh server
nonce. Payloads are encrypted at the transport payload boundary with a counter nonce and a
512-frame replay window, then reconnect before key limits. Only .NET `AesGcm` and HKDF are
used. The full design and threat table are in
[security.md](../architecture/security.md); it follows netcode 1.03 and records every
difference.

**Certificate decision.** A server with a domain uses a CA-issued certificate and normal
validation. A small server without one generates a self-signed certificate, prints its
SHA-256 fingerprint, and players enter that fingerprint once; the client checks it on every
login and never trusts a first certificate silently. The recommendation is to support both
modes, defaulting to CA when a certificate is configured and to the generated pinned
certificate otherwise.

**Why.** LiteNetLib does not encrypt. Today passwords and recovery messages cross UDP in
plain text, and game packets can be read or forged. Reusing the existing account, Argon2 and
recovery services behind TLS keeps passwords out of the game connection, and the netcode
token model gives a single-use, address-bound admission without inventing crypto.

**Costs.** Players on a pinned server must compare one fingerprint and update it if the
certificate changes. The login listener adds TLS/rate-limit work and operations. LiteNetLib
headers and traffic timing stay visible because encryption wraps payloads rather than the
datagram. Version 1 has no mid-session roaming, no in-band rekey and no multi-server token
failover; reconnect logs in again. Implementation lands in E05-03 and the E16 updates.
