# Security

This page is the design for secure login, connect tokens and encrypted game traffic. It
implements [ADR-063](../decisions/0063-udp-through-litenetlib-is-the-default-transport.md),
[ADR-082](../decisions/0082-accounts-and-characters-are-created-on-the-server.md) and the
proposed [ADR-086](../decisions/0086-secure-login-and-connect-tokens.md).

**Today this is not built.** Passwords, recovery messages and game packets cross the network
without protection. Use localhost or a trusted LAN until E05-03 and E16 updates land.

## Goals

- Passwords, recovery codes and account actions travel only inside TLS 1.3.
- Only a player with a valid, single-use connect token can enter the game connection.
- Every game message is encrypted and authenticated with a key unique to that connection
  and direction. Replayed, altered, expired or unknown messages are refused cheaply.
- A small server can be safe without buying a domain or running a certificate authority.
- An account security change ends old sessions and old tokens.
- Only standard .NET cryptography is used: `AesGcm` and HKDF-SHA256. We do not write a
  cipher, MAC, key exchange or hash.

## What is in scope

| Flow | Where | Why |
|---|---|---|
| Sign up, log in, password recovery, password change, account delete | TLS login endpoint | These carry passwords or recovery secrets |
| Character list, create and delete character, choose character | Secure game connection | Needs the logged-in account, no password |
| Game commands, snapshots, chat, content transfer | Secure game connection | Must not be read, forged or replayed |
| Admin console (`IAdminService`) | Local host seam | Not a network protocol; authorization and audit stay unchanged |

The login endpoint is a TCP listener inside the server program by default. It is separate from
the UDP game listener because passwords belong on TLS and game traffic belongs on UDP. The
game connection never sees a password.

## Login endpoint

### Transport

- TCP with `SslStream`, TLS 1.3 only (`SslProtocols.Tls13`). TLS 1.2 and older are refused.
- Default port `7778`; configured by `Server:Network:LoginPort` and `LoginHost`.
- Messages use the existing `FrameCodec` stream frames and `MessageRegistry` C# contracts,
  so generated serializers, bounds and golden-byte tests apply to login too.
- No HTTP, cookies or browser session. One TLS connection handles one account request, or
  one `Authenticate` followed by one authenticated action (`ChangePassword` or
  `DeleteAccount`), then closes.
- No client certificate. The server proves its identity with its certificate; the player
  proves identity with username and password inside TLS.
- The login listener never runs on the simulation tick. Database and Argon2 work stay on the
  existing off-tick services.

### Server certificate

Two modes. Both use the server certificate in the normal TLS handshake; no custom
handshake crypto.

| Mode | When to use | Server | Client |
|---|---|---|---|
| Domain (`Ca`) | Servers with a domain name; recommended for public servers | PEM certificate and key (or PFX) from the owner, e.g. Let's Encrypt | Normal OS trust store and hostname validation. No custom callback |
| Pinned (`Pinned`) | Small, self-hosted servers without a domain | Self-signed certificate generated once and saved by the owner, or supplied | Compares the certificate SHA-256 fingerprint with the fingerprint saved for that server address |

**Recommendation for a small server.** Without a configured certificate, generate one
self-signed ECDSA P-256 certificate on first start, save it (for example
`server-data/login-cert.pem`, owner-only permissions), and print its fingerprint in the server
console. The owner gives that fingerprint to players out of band. The client stores it once
per `host:loginport`, shows it when asked, and refuses a different certificate later.

**No trust on first use.** A client without a saved pin does not silently accept the first
certificate it sees. It stops and asks for the fingerprint. This is what stops a first-connect
man-in-the-middle from collecting a password.

The fingerprint is the 64 lower-case hex digits of SHA-256 over the DER certificate. The UI
may group them for reading; all 64 digits are stored and checked, never shortened.

**Rotation.**

- Domain mode: replace the certificate files. The listener loads a new certificate for new
  handshakes without dropping open sessions; a failed reload keeps the previous certificate
  and logs an error. Clients need no change because the CA chain validates the new
  certificate.
- Pinned mode: the fingerprint is the identity. Replacing the certificate changes it. The
  player sees "server identity changed", must get the new fingerprint from the owner, and
  explicitly reset the saved pin. The client never updates a pin automatically. Existing
  game sessions continue with their derived keys; new logins need the new pin.

Configuring a domain certificate selects `Ca`; otherwise the server uses `Pinned`. A server
that binds a non-loopback address must have a TLS login listener ready (supplied or generated
certificate). There is no plaintext mode.

### Messages and sequence

New messages:

- `LoginHello(ProtocolVersion Version, ContentHash ContractHash, string ClientVersion)`:
  first message on every TLS connection. The server checks version and contract hash and
  answers a mismatch with `ProtocolError` before reading credentials.
- `LoginResult(ushort ErrorCode, Guid AccountId, Guid ClientNonce, ReadOnlyMemory<byte>
  ConnectToken, string GameHost, ushort GamePort)`: result of `Authenticate`. The token is
  bounded; `ToString` never prints it or the root keys.
- `Authenticate` keeps its wire type and `ClientNonce`; it is used only on the login
  endpoint, and `ClientNonce` is echoed in `LoginResult` for request correlation.

Moved to the login endpoint without changing their meaning or safety rules:

- `Register` / `RegisterResult` (recovery code shown once)
- `RequestPasswordReset` / `PasswordResetRequested`
- `ResetPassword`
- `DeleteAccountWithToken`
- `ChangePassword` and `DeleteAccount` (sent on a TLS connection after an `Authenticate`
  on that same connection established the account; no account id is trusted from the client)

Removed from the game connection contract path: all of the above and `Authenticate`. The
game handshake rejects them if sent. Existing message ids stay stable and are not reused.

```mermaid
sequenceDiagram
    participant C as Client
    participant L as Login endpoint, TLS 1.3
    C->>L: TLS handshake (CA or pinned fingerprint)
    C->>L: LoginHello(version, contract hash)
    alt sign up
        C->>L: Register(name, password, invite code)
        L->>L: check sign-up mode, limits, password hash
        L-->>C: RegisterResult(error, recovery code once)
    else log in
        C->>L: Authenticate(name, password, client nonce)
        L->>L: Argon2 verify, attempt limits
        L->>L: make connect token for this account and client address
        L-->>C: LoginResult(token, game host and port)
    else recover or account action
        C->>L: recovery / change / delete message
        L->>L: existing recovery rules, limits and audit
        L-->>C: PasswordResetRequested or AccountActionResult
    end
    Note over C,L: Connection closes; credentials never go over UDP
```

`LoginResult` returns the token plus `GameHost` and `GamePort` from the server's configured
public game endpoint. If login fails, `ErrorCode` is non-zero and no token or address is
returned. Unknown account and wrong password keep one answer and equal work, as today.

### Login endpoint limits

These limits are defaults and validated configuration, added around the existing
`AuthenticationService`, `RegistrationService` and `AccountRecoveryService` limits:

| Limit | Default | Purpose |
|---|---|---|
| Concurrent TLS connections | 64 | Bound TLS and memory work |
| TLS handshake timeout | 5 s | Drop slow handshakes |
| Request timeout per connection | 10 s | Drop silent clients |
| Connections per IP | 30 per minute | Slow TLS floods from one address |
| Token issuance | 20 per minute per account, 60 per minute per address | Stop token spam after a valid login |
| Password attempts | Existing: 10/min name, 30/min address | Keep credential stuffing limited |
| Sign-up | Existing: 10/min address, 30/min server | Keep mode limits unchanged |
| Argon2 concurrency | Existing `PasswordHashingOptions.MaxConcurrentHashes` | Cap CPU per login |

Passwords, tokens, recovery codes and reset tokens never appear in logs or exception text.
Traces record only stable codes and categories.

## Connect token

The login endpoint issues a short-lived token. The game server accepts it once and uses its
root keys to derive this connection's traffic keys.

### Contents

The token is a versioned, compact binary value: no fixed 2 KiB padding.

**Clear header (also the AEAD associated data for the encrypted private part):**

| Field | Size | Notes |
|---|---|---|
| Version | 1 byte | `1` |
| Token key id | 1 byte | Selects the server token key; supports rotation |
| Expires at | 8 bytes | Unix milliseconds; server checks its own clock |
| Token nonce | 12 bytes | Random AES-GCM nonce for the private part |
| Token id | 16 bytes | Random identity for single-use history |

**Encrypted private part** (AES-256-GCM under the server's token key, 16-byte tag; not
readable by players or observers):

| Field | Size | Notes |
|---|---|---|
| Account id | 16 bytes | `AccountRecord.Id` |
| Credential version | 8 bytes | `AccountRecord.Version` at login |
| Client address family | 1 byte | `1` IPv4, `2` IPv6 |
| Bound client address | 4 or 16 bytes | Address the login endpoint saw |
| Client to server root key | 32 bytes | Random, independent per token |
| Server to client root key | 32 bytes | Random, independent per token |

**The login response also carries the two 32-byte root keys in clear** so the client can run
the key derivation. They travel only inside the TLS login connection. The UDP token request
carries the header and encrypted private part, never the clear root keys. The game server
decrypts the private part and uses the keys there, so a client cannot substitute different
keys.

**AAD for token encryption:** version, key id, expiry, token nonce and token id, plus a
fixed domain string for the token format version. Changing any header byte fails
authentication.

### Lifetime, single use and address binding

- **Lifetime:** 60 seconds by default. The server records
  `MaxConnectTokenLifetime = 60 s`; a token with `expiresAt - MaxConnectTokenLifetime`
  at or before server start time is refused (the netcode restart floor). Clients asking
  later simply log in again.
- **Single use:** the game server keeps a token history keyed by `tokenId` with state
  `Pending`, `Consumed` or `Expired`. A first valid request creates a `Pending` entry bound
  to the UDP source IP:port and 8-byte client salt. Retransmits from that same endpoint and
  salt may receive the cached challenge while the session handshake is alive. A different
  endpoint or salt, a `Consumed` entry, or an expired pending entry is ignored. On handshake
  acceptance the entry becomes `Consumed`. Consumed and expired entries admit nothing.
- **Address binding:** the first UDP request must come from the client address the login
  endpoint observed (IPv4 exact address; IPv6 `/64` so temporary addresses on one host do
  not break). A token presented from another address is ignored. The source UDP port is not
  fixed at login; it is bound on first use.
- **History bounds:** default 4096 unexpired entries (configuration, at least `4 *
  MaxSessions`). A full history refuses new tokens; it never evicts an unexpired entry.
  Entries are removed after their token expiry.
- **Token key:** 32 random bytes generated at server start with the OS RNG. `keyId` selects
  the current or previous key. Rotation on restart or operator request keeps the previous
  key for at most `MaxConnectTokenLifetime`, then drops it. A server instance key is never
  written to disk or sent to a client.

### Key derivation

Both sides derive separate keys from the token root keys, the client salt and the server
nonce. Only HKDF-SHA256 (`HKDF.DeriveKey`) is used.

- Client salt: 8 random bytes generated by the client for each connection attempt.
- Server nonce: 8 random bytes generated by the server for each pending handshake.
- HKDF salt input: `clientSalt || serverNonce` (16 bytes).
- HKDF input key: the token's direction root key (32 bytes).
- HKDF info: ASCII label.

| Key | Root key | Info label |
|---|---|---|
| Handshake client to server | `clientToServerKey` | `CryBits/1/handshake-c2s` |
| Handshake server to client | `serverToClientKey` | `CryBits/1/handshake-s2c` |
| Packet client to server | `clientToServerKey` | `CryBits/1/packet-c2s` |
| Packet server to client | `serverToClientKey` | `CryBits/1/packet-s2c` |

Each derived key is 32 bytes for AES-256-GCM. Handshake and packet keys are separate so a
nonce sequence never crosses the handshake/data boundary. Fresh client salt and server nonce
per attempt make retried handshakes, reused pending tokens and server restarts use disjoint
keys. That is the property netcode 1.03 gets from HChaCha20; .NET has no HChaCha20, so HKDF
with standard labels provides it without a new primitive.

### Token request and challenge

Handshake records run on the reliable ordered control channel before any game frame. Each
record has a type byte, version, header fields and AEAD ciphertext. AAD is the whole clear
header of that record; the 12-byte nonce is four zero bytes plus the 8-byte little-endian
handshake sequence.

1. **Client → server TokenRequest** (clear): token header, encrypted private part, 8-byte
   client salt. Retransmitted by the reliable transport. It contains no password and no
   clear root keys.
2. **Server checks** in this order: length/version bounds; expiry; restart floor; key selected
   by key id (current or previous) decrypt; parse; bound address; history state and source
   endpoint. The account and credential-version check runs off-tick in the session handshake.
   Invalid input is dropped silently.
3. **Server → client TokenChallenge**: header with token id, server nonce and sequence;
   body encrypted with `handshake-s2c` and a fixed record marker. It proves the server
   holds the token key and names the server nonce. If the server is full or refuses, it
   closes the connection without detail.
4. **Client verifies** the challenge with `handshake-s2c`, derives all four keys, and sends
   **TokenResponse** encrypted with `handshake-c2s` (header echoes token id and server
   nonce). The client records the keys only after the challenge verifies.
5. **Server verifies** the response, marks the token `Consumed`, installs the packet keys
   and returns the wrapped session to the session manager. The client installs the packet
   keys after sending the response. Because both records and the first game frame use the
   same reliable ordered control channel, the server sees TokenResponse before the
   encrypted `ClientHello`.

Handshake failures drop the packet or close the connection. They never return a different
error that tells an attacker which check failed.

## Encrypted game connection

### Where encryption sits

Encryption is a wrapper around the payload of an established transport session, inside
`CryBits.Networking`, not a LiteNetLib `PacketLayerBase`.

- `UdpTransportClient.ConnectAsync` receives the connect token, runs the token handshake,
  and returns a secure `ISessionChannel`.
- `UdpTransportListener` accepts the LiteNetLib peer, runs the token handshake before
  handing the session to `SessionManager`, and returns a secure `ISessionChannel` with
  verified `ConnectTokenClaims` (account id, credential version, token id, bound address).
- The wrapper encrypts every payload given to `SendAsync` and decrypts every payload before
  `ReceiveAsync` returns it. The upper layers keep using `FrameCodec`, channels and message
  contracts unchanged.

Why not `PacketLayerBase`:

- It is one global hook with no peer identity. Per-peer keys would need a mutable endpoint
  map, and the hook runs before LiteNetLib has parsed the connection request.
- It wraps LiteNetLib's own unencrypted connect/accept/ping/ack packets, so activation would
  race in-flight reliable retransmissions and would require parsing LiteNetLib internals
  that are not a stable contract.
- The payload wrapper is testable without LiteNetLib, works over loopback in tests, and
  keeps encryption above the transport instead of entangled with it.

The trade-off is that LiteNetLib headers (channel, sequence, ack, keepalive, packet sizes
and timing) stay visible. They carry no game data, and altering them can only cause drops
or reordering, which is a denial of service, not forged game state. The encrypted payload
binds the transport channel in its AAD, so an attacker cannot move a valid message to
another channel. This metadata leak is listed in the threat table and is a recorded
difference from netcode.

### Secure payload record

After the handshake, every payload from upper layers is wrapped as:

| Field | Size | Notes |
|---|---|---|
| Version and type | 1 byte | Secure envelope version and record kind |
| Sequence | 8 bytes | Per-direction 64-bit counter, little-endian, in clear |
| Ciphertext | same as plaintext | AES-256-GCM |
| Tag | 16 bytes | GCM authentication tag |

Overhead is 25 bytes per payload. Snapshot packet budgets must subtract it (E05-04).

- Key: `packet-c2s` on client sends and server receives; `packet-s2c` on server sends and
  client receives. Never the root key.
- Nonce: 12 bytes = four zero bytes + the 8-byte little-endian sequence. One key is used in
  one direction only, so the nonce space is disjoint.
- AAD: version/type byte, sequence bytes and a one-byte transport channel (`ChannelKind`).
  Altering the channel, sequence, type or payload fails authentication.
- The sender increments its counter for every wrapped payload and never reuses a key/nonce
  pair.

### Replay window

Each direction keeps a 64-bit highest accepted sequence and a 512-bit received bitmap.

1. Parse the envelope; reject short or over-limit frames before allocation or decryption.
2. Reject `ulong.MaxValue` and any sequence outside the window:
   `highest >= 512 && sequence <= highest - 512` (subtraction side, no unsigned overflow).
3. If the sequence is already marked received, drop it.
4. Decrypt and verify the tag into a buffer.
5. Only after success mark the bit and advance `highest` (clearing the bitmap when the jump
   is at least the window). A failed tag never changes the window.

Invalid packets are dropped without a reply and without logging payload bytes. A session
counts authentication failures; 16 failures in 10 seconds closes it. A closed session
zeroes its keys and discards its window.

### Limits before a key change

Keys are never rekeyed in place under one connection. A new connection always starts from a
new token, fresh client salt and fresh server nonce, so it has fresh keys. Before any counter
can wrap or a key lives too long, the server closes the connection and the client logs in
again:

| Limit | Default | Action |
|---|---|---|
| Frames per direction per key | `2^32` | Close with `ProtocolViolation` (or key rotation close reason) |
| Bytes per direction per key | `2^40` (1 TiB) | Same |
| Session key age | 24 hours | Same |
| Sequence | Never reused; `ulong.MaxValue` reserved | Reject; sender closes before wrap |

Both sides reject a sequence at or above the frame limit. The client treats the close as a
normal reconnect: it requests a new token over TLS and repeats the character flow. Reconnect
is also the answer to network loss and address change.

## Reconnecting, address change and server restarts

- **Reconnect:** a dropped secure session is gone, along with its keys. The existing
  character claim and save path end normally, then the client logs in again over TLS
  (password is held only in client memory for the play session and cleared on logout), gets
  a new token and reconnects. Character selection waits for the previous claim/save like
  any other session. A new token is always required; an old one is consumed or expired.
- **Address change (roaming):** version 1 keeps a session bound to its UDP endpoint, as
  LiteNetLib already does. A packet from a new IP or port does not continue the session;
  the client reconnects and logs in again. Mid-session roaming is not supported because it
  would need endpoint migration without weakening address binding and the replay state.
- **Server restarts:** the token key and token history live in memory. After restart,
  old tokens fail decryption, and the restart floor refuses any token that could have been
  issued before start even if a separate login service shares a key. Old sessions drop;
  clients reconnect with fresh logins. Saved characters come from the normal save path.
- **Multiple sessions:** one account may have several sessions (for different characters),
  as today. Every login issues a distinct single-use token. The existing character claim
  still prevents two sessions using one character. A token is never usable twice.
- **Account security changes:** password change, password reset, recovery-code use,
  admin reset, disable or delete bumps the account credential version and calls the existing
  `IAccountSessionTerminator` so active sessions close with `AccountSecurityChanged`.
  Tokens carry the version they were issued for; the game server checks it against the
  account before admitting character access. Old tokens then fail even if still unexpired.
- **Revoking tokens:** there is no per-token revocation list. Short lifetime, single use,
  credential-version checks, session termination on change, key rotation on restart and
  account disable cover revocation. An operator emergency is a server restart or an account
  credential action.

## Denial of service and abuse limits

- **Before a token is proven:** bound pending handshakes separately from accepted sessions
  (`MaxPendingSecureHandshakes = 512`, per source IP 8), reject new LiteNetLib connection
  requests when the pending or active cap is reached, time out a silent handshake in 5
  seconds, cap token requests at 512 bytes and reject malformed lengths/versions before
  decryption. A full token history refuses new tokens. A bad token gets no reply, so the
  server never amplifies traffic.
- **After a token is proven:** existing `MaxSessions`, per-channel send queues, inbound
  capacity and command rate limits apply. A session whose token is refused or whose address
  does not match is never handed to `SessionManager`.
- **Login endpoint:** the limits in the login table above, plus the existing Argon2
  concurrency cap and generic failure answers. Unknown accounts do dummy hash work, so
  account existence is not observable by timing.
- **Volumetric floods and on-path drops:** a server or host without a scrubbing/firewall
  layer cannot stop a saturated link; these limits bound server CPU, memory and session
  amplification.

## Threat table

| Threat | Impact | Mitigation | Residual risk |
|---|---|---|---|
| Password or code read on the game connection (today's path) | Account takeover | Login, sign-up, recovery, password change and delete use TLS 1.3 only; game handshake rejects account messages; no password on UDP | Password remains in client memory while playing; local malware/keylogger out of scope |
| Man-in-the-middle on the login connection | Credential theft, fake server | TLS 1.3; CA validation in domain mode; pinned SHA-256 certificate in small-server mode; no TOFU; reject before reading credentials | Player ignores a changed pin; compromised CA trust store; owner gives wrong fingerprint |
| Connect token stolen or copied | Session hijack within token life | TLS in transit; 60 s expiry; single use; bound to client IP; encrypted server challenge; source endpoint + salt pending check | Theft from client memory or an attacker on the same bound IPv4 `/32` or IPv6 `/64`; limited to 60 s and one use |
| Replayed token or old token after restart | Re-entry as another player | Consumed history never reopens; pending admits only same endpoint+salt; restart floor; per-process random token key | Pending handshake retransmit window (seconds) on the same address and salt |
| Token forged by a client | Unauthorized login/session | AES-256-GCM with a server-only key; keys derived from root keys the client cannot invent; standard HKDF only | Server memory/key disclosure; implementation bug (tested and fuzzed) |
| Game packet sniffing | Reading private state or chat | AES-256-GCM per direction with per-connection keys; fresh salts/nonces | Packet sizes, timing and LiteNetLib channel/ack metadata remain visible |
| Game packet tampering or injection | Cheating, forged commands/snapshots | AEAD tag over payload and AAD (channel, sequence, type); rejected before decode; tampered channel fails tag | On-path attacker can drop or delay (availability), not forge accepted state |
| Replay or reorder attack on game packets | Stale commands or snapshot replay | 64-bit per-direction sequence, 512-frame window, tag checked before window update, overflow-safe test | None beyond packet drop; implementation bugs covered by boundary/overflow tests |
| Cross-connection or nonce reuse | Plaintext recovery, forgery | Fresh client salt and server nonce per attempt; token single-use; separate handshake and packet HKDF labels; counter never wraps; reconnect before key limits | Random generator failure on platform; tests cover known vectors and restart paths |
| Unauthenticated UDP flood or spoofed source | CPU/memory/session exhaustion, amplification | Token needed before a session; pending handshake cap/timeouts; per-IP pending cap; silent drops; no response larger than request; address binding + challenge | Volumetric bandwidth DDoS and on-path drops remain |
| TLS login flood or credential stuffing | CPU exhaustion, account lockout nuisance | Concurrent connection cap, handshake/request timeouts, per-IP connection limit, existing Argon2 concurrency and attempt limits, generic timing/answers | Distributed credential stuffing; rate limits can slow real users under attack |
| Stolen recovery code, reset token or email | Account takeover | TLS only; recovery rules unchanged: hashed, single-use, expiring, generic email result, password reset ends sessions; rate limited | Email account compromise; recovery code shown once at sign-up if copied |
| Admin or recovery flow abuse | Unauthorized reset or deletion | Existing admin authorization seam, audit and optimistic version checks stay; reset bumps credential version and ends sessions; no secrets in results/logs | Compromise of host/admin environment; out-of-scope mail delivery |
| Session hijack by dropping a connection and racing the reconnect | Character or account access | Single-use token, character claim and save path, credential version check, address binding; reconnect must log in again | Shared account/password; stolen session keys or client malware |
| Account enumeration from login/sign-up | Discovering valid names | Existing generic credentials answer, dummy hash work, equal sign-up behavior where possible, rate limits | Sign-up name-taken rules still reveal taken names as designed; timing noise |

## Differences from netcode 1.03

Our design follows the netcode connect-token model ([netcode 1.03 standard](https://github.com/mas-bandwidth/netcode/blob/main/STANDARD.md)).
Every difference and its reason:

| Netcode 1.03 | CryBits | Why |
|---|---|---|
| Complete custom UDP protocol with its own reliability, ack, merge, ping, disconnect and packets 0-6 | LiteNetLib carries reliability/channels; encryption wraps payloads after the LiteNetLib connection and a token handshake | ADR-063 fixes LiteNetLib; do not rebuild reliability or depend on LiteNetLib internals in a global packet layer |
| XChaCha20-Poly1305 / ChaCha20-Poly1305 via libsodium; HChaCha20 key derivation | AES-256-GCM and HKDF-SHA256 from .NET (`AesGcm`, `HKDF`) | Only standard .NET cryptography allowed; no new packages; AesGcm is hardware accelerated where available |
| Fixed 2048-byte public / 1024-byte private token buffers, 1-32 server addresses, 256-byte user data | Compact versioned token (~230 bytes) with account id, credential version, bound address, single game endpoint and two root keys | One CryBits server process serves the game; no multi-server failover yet; smaller datagram and simpler parse |
| Token AAD = version + protocol id + expire timestamp | Token AAD = version + key id + expiry + nonce + token id + domain string | Binds every clear header field; server instance key already scopes the token to this server |
| Connection request packet carries token + client salt; server global sequence starts at 2^63 for pre-slot keep-alive/denied packets | Handshake records are reliable control payloads with separate HKDF handshake keys; no pre-slot packet key sharing | Handshake keys have their own sequence and never overlap packet keys; reliable records follow the existing transport |
| Packet nonce = four zero bytes + sequence; sequence numbers start at 0 per slot, server global at 2^63 | Same nonce layout; separate 64-bit counter per direction and per connection; no global sequence | Packet keys activate only after TokenResponse, so no pre-slot packets exist under packet keys |
| Replay window guide of 256 entries | 512-frame window | Covers command/snapshot mix with higher rate and loss |
| Token lifetime set by backend; standard has no explicit key age limit | 60 s token default; explicit 2^32-frame, 1 TiB and 24 h connection key limits, then reconnect | Bounds AES-GCM use and session key lifetime; reconnect is simpler than in-band rekey |
| Backend is a separate HTTPS service and tokens are requested repeatedly by the client | Login endpoint runs inside `CryBits.Server` by default over TLS 1.3; reconnect logs in again with password | Engine ships one server program; no session-cookie service or extra database schema |
| Token history keyed by HMAC, pending/consumed in memory/optional durable | History keyed by token id with pending/consumed/expired in memory; never evicts unexpired entries; full refuses | Matches standard principle; per-process random key + expiry floor handle restarts without durable storage |
| Client may have up to 32 server addresses and fail over | One game endpoint per token; no mid-session roaming; reconnect creates a new token | One server process target; keeps address binding and flow simple |
| Whole datagram encrypted, including protocol headers | Only framed payloads encrypted; LiteNetLib headers/metadata are visible; AAD binds channel | Avoids fake reliability/header encryption and LiteNetLib internals; metadata is documented residual risk |
| No account database concept in protocol | Token carries account id and credential version; password change invalidates tokens | Connects netcode token model to ADR-082 accounts and E16 recovery |

## Migration from today's code

The current handshake carries passwords and recovery messages on the UDP control channel.
The move happens in E05-03 and E16 follow-up work. Existing recovery and sign-up safety rules
must be preserved, not rewritten weaker.

| Area | Current touch point | Change |
|---|---|---|
| Login messages | `src/CryBits.Networking/Messages/SessionMessages.cs`, `MessageIds.cs`, `MessageRegistry.cs`, `MessageLimits.cs` | Add `LoginHello`, `LoginResult`; move account/recovery messages to login endpoint use; keep ids stable and bounded `ToString` |
| Contract hash | `src/CryBits.Networking/Versioning/NetworkContract.cs` | Contract changes once; client/server and login endpoint check it together. Development mismatch naming stays |
| Game handshake | `src/CryBits.Networking/Handshake/ServerHandshake.cs`, `ClientHandshake.cs`, states/actions/options | Remove `Authenticate` step. Token claims establish the account before `ClientHello`; after compatible `ClientHello`/`ServerHello` the server sends `AuthResult` and goes to character selection |
| Server session pipeline | `src/CryBits.Server/Sessions/SessionHandshake.cs` | Remove `AcceptAuthenticate`, register, recovery, password/delete handlers; validate token claims' account/credential version off-tick; keep character list/create/delete/select |
| Server session identity | `src/CryBits.Server/Sessions/SessionActor.cs`, `SessionManager.cs`, `SessionMessage.cs`, `src/CryBits.Server/Composition/ServerSessionActorFactory.cs` | Carry token claims instead of password auth result; keep existing `AccountSessionGate`/`IAccountSessionTerminator`; close on credential mismatch |
| Session close reasons | `src/CryBits.Server/Sessions/SessionCloseReason.cs`, `src/CryBits.Networking/Abstractions/TransportCloseReason.cs`, `TransportErrorCode.cs` | Add explicit close/error codes for token rejected/expired, key limit, security change without leaking which check failed |
| Secure transport | New folder `src/CryBits.Networking/Security/` | Token struct/codec/issuer/validator, token history, key schedule, AesGcm envelope, replay window, token handshake, `SecureSessionChannel`; no new package |
| UDP transport | `Udp/UdpTransportListener.cs`, `UdpTransportClient.cs`, `UdpHost.cs`, `UdpSession.cs`, `UdpTransportOptions.cs` | Token handshake gating, pending caps/timeouts, per-IP pending, wrapper; token option/credential on client connect; claims exposure |
| Transport contracts | `src/CryBits.Networking/Abstractions/ITransportClient.cs`, `ITransportListener.cs`, `ISessionChannel.cs`, `SendOptions.cs` | Add token credential to connect and claims to accepted secure session; loopback stays trusted and supplies local claims without TLS |
| Login endpoint | New folder `src/CryBits.Server/Login/` | `SslStream` TLS 1.3 listener, certificate provider (CA/pinned, reload), TLS connection state machine, reuse `IAuthenticationService`, `IRegistrationService`, `IAccountRecoveryService`, token issuer |
| Server options/composition | `src/CryBits.Server/Options/ServerNetworkOptions.cs`, `ServerOptions.cs`, `ServerOptionsValidator.cs`, `src/CryBits.Server/Composition/ServerCompositionExtensions.cs`, `ServerRuntime.cs`, `UdpServerTransportFactory.cs` | Login host/port, public game endpoint, TLS mode/cert paths, pending/token limits; start/stop login listener; validate non-loopback has TLS |
| Client login and connect | `Client/Session/LiveClientSession.cs`, `SessionContracts.cs`, new client login connection, `Client/Connection/ClientConnectionFactories.cs` (`UdpClientConnectionFactory`), `ClientCompositionOptions.cs`, `LaunchOptions.cs` | Call TLS login endpoint, store pin/CA settings, pass token to UDP connect; reconnect re-logs in; keep loopback local path |
| Recovery / account actions | `RecoveryHandshakeTests.cs`, `RegistrationHandshakeTests.cs`, `OnlineHandshakeTests.cs`, `LiveClientSession` account methods | Tests and client become TLS login-endpoint flows; recovery code single-use/expiry, session termination, admin auth/audit unchanged |
| Existing comments | `Networking/Framing/FrameHeader.cs` says TLS protects the header | Update when encryption lands; secure payload wrapper now protects payload header |
| Snapshot budget | `src/CryBits.Networking/Snapshots/SnapshotFragmentOptions.cs` / E05-04 | Reserve 25 bytes of secure envelope plus LiteNetLib/frame headers when fitting one packet |

E16-03 recovery and E16-01 sign-up semantics must not change while their messages move:
single-use expiring recovery/reset tokens, hashed recovery codes, generic email result,
password-reset session termination, admin authorization and audit, optimistic version guards.
Only the transport moves from the UDP handshake to the TLS login endpoint. The open E16
items (client recovery UI, mail transport seam, lost-response behavior) stay with E16.

### Implementation order for E05-03

1. `CryBits.Networking/Security`: token codec/issuer/validator, key schedule, secure envelope,
   replay window, handshake state machine, unit/golden/fuzz tests. No server dependency.
2. Transport integration: secure channel over UDP and loopback test wrapper; pending caps;
   `UdpTransportClient` token input; `UdpTransportListener` claims output; close/error codes.
3. Server login endpoint: TLS 1.3 listener in `CryBits.Server/Login`, certificate provider
   (CA and pinned), login routing to existing account services, token issuance and limits;
   server options and lifecycle.
4. Contract and handshake migration: add `LoginHello`/`LoginResult`, remove password step
   from game handshake, move recovery/password/delete actions to TLS, update client login and
   reconnect, preserve E16 behavior.
5. Abuse, limits and review: login/pending/history limits, rate limits, fuzz readers,
   packet-capture test, token replay/expiry/address/restart/credential-version tests, and a
   second security review focused on attacks (per E05-03 acceptance).

### Acceptance tests for the implementation

Unit and golden (fixed inputs):

- Token codec: golden bytes, field boundaries, unknown version/key id, oversized/truncated
  input, decrypted key material never in `ToString` or logs.
- HKDF key schedule: fixed inputs produce fixed 32-byte keys; handshake and packet keys
  differ; directions differ; changing salt or nonce changes keys.
- Replay window: in-order, gaps, duplicates, old outside window, window boundary, jump by
  more than 512, near-zero and near-`ulong.MaxValue` overflow case, no advance on tag fail.
- Token history: pending same endpoint+salt retry accepted; different endpoint/salt
  rejected; consumed rejected; expired rejected; full history refuses; restart floor rejects;
  key rotation accepts previous key only until lifetime ends.

Integration and attack:

- TLS login: TLS 1.3 only (TLS 1.2 client refused), CA and pinned modes, pin mismatch
  fails before any request bytes, self-signed generation/rotation, limits and generic errors,
  no password in captured logs.
- Full flow: log in -> token -> encrypted handshake -> character -> spawn; a packet capture
  shows no readable username, password, chat or snapshot bytes; altered/replayed/expired/
  wrong-key packets are refused without closing unrelated sessions or logging secrets.
- Reconnect and change: network drop reconnects with new token; old token cannot reconnect;
  password change ends sessions and refuses old tokens; account disable/delete refuses;
  server restart refuses every pre-restart token.
- Abuse: pending handshake cap/timeouts, per-IP cap, history full, login concurrency caps and
  rate limits; fuzz token, handshake and secure-frame readers with random bytes.
- Existing tests preserved: recovery code single-use/expiry, email generic result, admin
  authorization/audit, character claim/save recovery, sign-up modes and limits.

## Non-goals

- No new cryptography package, certificate authority, ACME client, OAuth/SSO, second factor,
  email transport, or browser login.
- No seamless mid-session roaming; no multi-server failover or load-balanced connect tokens
  yet.
- No in-band rekey; reconnect gives new keys.
- No transport-header encryption or hiding packet sizes/timing.
- No persistent long-lived session cookies/refresh tokens in this design; reconnect logs in
  again.
- No protection against a compromised player machine, compromised server memory, or a
  network-level volumetric flood.

## Open review points

- Confirm the payload wrapper (with documented metadata leak) is acceptable instead of a
  LiteNetLib packet layer.
- Confirm the certificate choice in [ADR-086](../decisions/0086-secure-login-and-connect-tokens.md):
  CA certificate when configured, otherwise generated self-signed certificate with a pinned
  fingerprint, no trust on first use.
- Confirm the explicit key-use limits and forced reconnect (24 h / `2^32` frames / 1 TiB).
- Confirm address binding scope (IPv4 exact, IPv6 `/64`) and that version 1 has no roaming.
