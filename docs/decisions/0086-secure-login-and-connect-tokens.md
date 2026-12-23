# ADR-086: Login uses TLS and game traffic uses connect-token keys

**Status:** accepted · 2026-12-23 (decided by the orchestrator for the owner)

Login, sign-up, recovery and password actions run on a separate in-process TCP login
endpoint over TLS 1.3 or 1.2 with ECDHE and AEAD. It issues a short-lived, single-use connect token bound to the
canonical client address. The game connection starts by presenting that token; both sides
derive per-direction AES-256-GCM keys with HKDF-SHA256 from the token root keys, a fresh
client salt and a fresh server nonce. `LoginResult` carries the token and both 32-byte root
keys only inside TLS, with exact field order, bounded lengths and redacted `ToString`.
Payloads are encrypted at the transport payload boundary with one shared per-direction
counter across all channels, an atomically reserved counter nonce and a 512-frame replay
window for each channel, then reconnect before key limits. Only .NET `AesGcm` and HKDF are used. The full
design, byte layouts and threat table are in
[security.md](../architecture/security.md); it follows netcode 1.03 and records every
difference.

**Certificates.** The mode is an explicit option, `Ca` or `Pinned`. A server with a domain
uses a CA-issued certificate and normal OS validation plus leaf checks with fail-closed
`Online` revocation. A small server without one uses `Pinned`: it generates an ECDSA P-256
self-signed certificate with owner-only key permissions, valid for 20 years, and prints the
client command with its SHA-256 fingerprint. The pin is the trust, not the date. A client
never trusts a remote certificate it was not given a pin for (no trust on first use). A
client on the same computer as the server needs no pin. Neither mode falls back to the
other. When `Mode` is omitted, validation resolves `Ca` if a certificate is configured,
otherwise `Pinned`. Only single player runs without a login and unencrypted.

The game client takes the pin as `--pin`. A field on the login screen is still to be built;
until then a player on a remote pinned server starts the client from that command.

**Before a token is proven.** Pending handshakes have their own pool of up to `MaxSessions`
slots over and above the player slots (capped by `MaxPendingSecureHandshakes = 512`) and take
no player slot; one canonical address holds at most 4 login connections and 2 pending
handshakes. Oversized or silent connections are closed, and a bad token gets no reply.
LiteNetLib accepts a UDP connection before our token exchange without an address-validation
cookie, so forged source addresses can still fill the pending pool and delay new joins (while
existing players keep their slots); stopping spoofed floods requires an address cookie or a
firewall in front of the server.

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
certificate changes. TLS 1.2 stays on offer for as long as macOS clients cannot use 1.3.
The login listener adds TLS/rate-limit work and operations. LiteNetLib
headers and traffic timing stay visible because encryption wraps payloads rather than the
datagram. Version 1 has no mid-session roaming, no in-band rekey, no separate login service
and no multi-server token failover; reconnect logs in again. Implementation lands in E05-03
and the E16 updates.
