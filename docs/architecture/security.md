# Security

This page is the design for secure login, connect tokens and encrypted game traffic. It
implements [ADR-063](../decisions/0063-udp-through-litenetlib-is-the-default-transport.md),
[ADR-082](../decisions/0082-accounts-and-characters-are-created-on-the-server.md) and
[ADR-086](../decisions/0086-secure-login-and-connect-tokens.md).

**Built in E05-03.** The login endpoint, connect tokens and encrypted game traffic run as
described here. Still missing: a fingerprint field on the game client's login screen
(players pass `--pin` for now). Linux and Windows are untested for this path.

## Goals

- Passwords, recovery codes and account actions travel only inside TLS 1.3 or 1.2.
- Only a player with a valid, single-use connect token can enter the game connection.
- Every game message is encrypted and authenticated with a key unique to that connection
  and direction. Replayed, altered, expired or unknown messages are refused cheaply.
- A small server can be safe without buying a domain or running a certificate authority.
- An account security change ends old sessions and old tokens.
- There is no plaintext network mode. The only unauthenticated path is local loopback.
- Only standard .NET cryptography is used: `AesGcm` and HKDF-SHA256. We do not write a
  cipher, MAC, key exchange or hash.

## What is in scope

| Flow | Where | Why |
|---|---|---|
| Sign up, log in, password recovery, password change, account delete | TLS login endpoint | These carry passwords or recovery secrets |
| Character list, create and delete character, choose character | Secure game connection | Needs the logged-in account, no password |
| Game commands, snapshots, chat, content transfer | Secure game connection | Must not be read, forged or replayed |
| Admin console (`IAdminService`) and existing network admin messages (`AdminCommandRequest`/`AdminCommandResult`, ids 115/116) | Local host seam and authenticated secure game connection | Not changed by this design; authorization and audit stay unchanged; the login endpoint rejects admin messages by purpose |

The login endpoint is a TCP listener inside the server program. It is separate from the UDP
game listener because passwords belong on TLS and game traffic belongs on UDP. The game
connection never sees a password. The login endpoint and the game listener must be in the
same server process (state version 1); see [Token key lifecycle](#token-key-lifecycle).

**No plaintext network mode.** No option, client fallback or listener permits passwords,
account actions or game traffic in clear on a non-loopback interface. The loopback trusted
path is only for local in-process/loopback connections; see
[Loopback trusted path](#loopback-trusted-path).

## Login endpoint

### Transport

- TCP with `SslStream`, TLS 1.3 or TLS 1.2, nothing older and no renegotiation. TLS 1.2 is
  offered because macOS clients cannot negotiate 1.3 through `SslStream`, so a Mac could not
  join a Linux host. Linux and macOS restrict TLS 1.2 to ECDHE with AEAD ciphers; Windows
  uses the system's cipher order, which .NET cannot restrict.
- Default port `7778`; configured by `Server:Network:LoginHost`, `LoginPort`, and the TLS
  options described below.
- The login endpoint is in-process with the game listener and shares its token key ring,
  history, `AccountSessionGate` and injected clock. There is no remote login service, no
  shared-key file and no option to point the game listener at another login process.
- Messages use the existing `FrameCodec` stream frames and `MessageRegistry` C# contracts,
  so generated serializers, bounds and golden-byte tests apply to login too.
- No HTTP, cookies or browser session. One TLS connection handles one request purpose and
  closes: a sign-in (`LoginPurpose.SignIn`) ends after `Authenticate` and `LoginResult`; an
  account action (`LoginPurpose.AccountAction`) is one `AccountActionAuthenticate` followed
  by one `ChangePassword` or `DeleteAccount`; a recovery connection
  (`LoginPurpose.Recovery`) handles sign-up or recovery messages only.
- No client certificate. The server proves its identity with its certificate; the player
  proves identity with username and password inside TLS.
- The login listener never runs on the simulation tick. Database and Argon2 work stay on the
  existing off-tick services.

### Certificate mode

The certificate mode is an explicit configuration value,
`Server:Network:LoginTls:Mode`, an enum with exactly two values: `Ca` and `Pinned`. The
mode is never guessed at run time from file presence; when the option is omitted, startup
validation resolves it once and logs the resolved mode: `Ca` when certificate files are
configured, otherwise `Pinned`. Both modes are supported, as decided in
[ADR-086](../decisions/0086-secure-login-and-connect-tokens.md).

| Mode | When to use | Server | Client |
|---|---|---|---|
| `Ca` | Servers with a domain name; recommended for public servers | PEM certificate and key (or PFX) from the owner, e.g. Let's Encrypt. A `Ca` server with no configured certificate fails validation; it never falls back to a generated certificate | Normal OS trust store and hostname validation, plus the leaf checks below |
| `Pinned` | Small, self-hosted servers without a domain | Self-signed certificate generated once and saved by the owner, or supplied | Compares the leaf certificate SHA-256 fingerprint with the fingerprint saved for that exact `host:loginport` |

**Small-server default.** In `Pinned` mode with no certificate configured, generate one
self-signed ECDSA P-256 certificate on first start, save the certificate and private key
under `server-data/` with owner-only permissions (directory `0700`, files `0600` on Unix;
restrictive ACL on Windows), and print the fingerprint in the server console. The owner
gives that fingerprint to players out of band. The client stores it once per
`host:loginport`, shows it when asked, and refuses a different certificate later. Failure
to generate, write or restrict the private key fails startup of the login listener; it
never starts with a weak file permission or a new ephemeral certificate.

**Generated certificate profile.** The generated certificate is a self-signed ECDSA P-256
key with a SHA-256 signature, `BasicConstraints CA=false`, `KeyUsage digitalSignature`,
EKU `serverAuth`, and a subject alternative name (SAN) containing the configured public
login host (DNS name or IP literal); a loopback-only server also includes `localhost`,
`127.0.0.1` and `::1`. It is never a CA and has no wildcard name. Validity is
`notBefore = generation time - 5 minutes` (clock-skew allowance) and
`notAfter = generation time + 20 years`, using the injected clock. The pin, not the date,
is the trust, so a small server must not lock its players out once a year.
A supplied `Pinned` certificate must meet the same profile (key type/size, EKU, key usage,
validity window, SAN matching the connect host) or startup validation fails.

**Pinned replacement.** The server never rotates a `Pinned` certificate by itself, because
that would silently change the fingerprint. An owner who replaces it gives players the new
fingerprint; a player who passes `--pin` with it replaces the saved one. An expired
certificate is refused by both sides.

**Explicit mode validation.**

- `Mode = Ca` requires a certificate and private key; missing or unreadable files fail
  validation. It never silently switches to `Pinned`.
- `Mode = Pinned` may use supplied certificate files or generate one once. If the key file
  is group- or world-readable on Unix, startup refuses and reports the permission problem
  without printing key bytes.
- An unknown mode value fails validation. A non-loopback login listener always requires a
  ready certificate in the resolved mode.

**Certificate checks, both modes.** Before any application data is written or accepted,
the client checks the leaf certificate is currently inside its `notBefore`/`notAfter`
validity window, has the server authentication EKU (`1.3.6.1.5.5.7.3.1`), the
`digitalSignature` key usage, an allowed key: ECDSA P-256 (or P-384) or RSA at least
2048 bits, and a SAN matching the canonical connect host (DNS name or IP literal). In
`Ca` mode it also validates the chain against the OS trust store and the hostname with
`SslStream`'s normal validation and uses `CertificateRevocationCheckMode = Online`.
Revocation checking is fail-closed: if the revocation service cannot be reached (offline
client, blocked OCSP/CRL, lookup timeout), the handshake is refused with a generic
certificate error and no credentials are sent; an offline LAN uses `Pinned` mode instead.
In `Pinned` mode it ignores the OS trust store and revocation for this server and compares
the SHA-256 of the leaf DER bytes with the stored pin using constant-time comparison
(`CryptographicOperations.FixedTimeEquals`).

The fingerprint is the 64 lower-case hex digits of SHA-256 over the DER-encoded leaf
certificate. The UI may group them for reading; all 64 digits are stored and compared,
never shortened.

**Pin store.** The pin is authoritative for the exact key `host:loginport`. The host is
canonicalised (trimmed, lower-cased, no trailing dot, IPv6 literal in brackets) and the
port is decimal; a pin for `example.org:7778` never matches `example.org:7779` or another
name. The store is an owner-only client file written atomically. The client never accepts
a pin from the server, never updates a pin automatically and never stores a certificate
chain in place of the pin.

**Reject before credentials.** Pin or CA validation happens in the TLS handshake
callback. The client writes `LoginHello` and credentials only after the handshake succeeds
and certificate validation passes; a mismatch aborts the connection and the client clears
the password it buffered. No request bytes are sent to an unauthenticated server.

**No trust on first use.** In `Pinned` mode, a client without a saved pin for the target
`host:loginport` does not accept the first certificate it sees. It stops, shows the
fingerprint it received and asks the player to enter the owner's out-of-band fingerprint.
A player-entered value must match all 64 digits against the presented leaf; cancellation
stores nothing and closes the connection. This is what stops a first-connect
man-in-the-middle from collecting a password.

**Resumption, tickets and 0-RTT.** The verified .NET `SslStream` control surface is the
`AllowTlsResume` property on both `SslClientAuthenticationOptions` and
`SslServerAuthenticationOptions` (default `true`); the listener and client set
`AllowTlsResume = false`, and no session-ticket cache is kept. `SslStream` exposes no
early-data/0-RTT API, and the login protocol never sends or accepts 0-RTT data. Every
connection still runs the certificate validation callback and the client never writes
request bytes until the full handshake completes. Tests attempt a resumed session and a
mismatched pin to prove validation is not skipped.

**Rotation.**

- `Ca` mode: replace the certificate files. The listener loads a new certificate for new
  handshakes without dropping open sessions; a failed reload keeps the previous
  certificate and logs a category-only error. Clients need no change because the CA chain
  validates the new certificate.
- `Pinned` mode: the fingerprint is the identity. Replacing the certificate changes it.
  The player sees "server identity changed", must get the new fingerprint from the owner,
  and pass it explicitly (with `--pin`, which replaces the saved pin for that endpoint).
  The client never updates a pin automatically from the server. Existing game sessions
  continue with their derived keys; new logins need the new pin.

### Client trust mode and pin entry

**This computer needs no pin.** With no trust mode and no pin, a client connecting to a
loopback address accepts the certificate the server presents and saves nothing: whoever
could answer in its place already runs on that computer. The login and game traffic are
still encrypted.

**The game client.** `--pin <fingerprint>` is how a player enters a pin, `--trust-ca` selects
`Ca` mode, `--login-port` changes the port and `--pin-store` the file. The server prints the
ready client command with its fingerprint. The `PinEntry` callback described below is there
for a login-screen field that does not exist yet.

The client has an explicit trust record per canonical `host:loginport`:
`{ Mode: Ca | Pinned, Pin: 64 lower-case hex digits only when Mode = Pinned }`. The mode is
chosen explicitly by the client connection setting (`LoginTrustMode` in client options/launch
options) or by the pin-entry flow before any credentials are read; it is never inferred from
the server's certificate or accepted from a server message.

- **Default for a new remote endpoint:** `Pinned` with no stored pin. The first connection
  runs a pin-entry flow. The client performs a TLS handshake whose validation callback
  captures the presented leaf DER and rejects it (no application data and no credentials
  are sent). It shows the presented fingerprint and requires the player to enter the
  64-hex-digit fingerprint they received from the owner out of band. Only an exact match
  against the presented leaf stores the pin atomically for that exact `host:loginport`; the
  client then starts a fresh TLS connection, validates the pin in the handshake callback,
  and only then writes `LoginHello` and credentials. A wrong entry or cancel stores nothing
  and closes. The observed certificate is never saved as trust on its own, so this is not
  trust on first use.
- **Explicit `Ca` mode:** the client may be configured with `Mode = Ca` for a
  `host:loginport`. It then performs OS chain and hostname validation, the leaf profile
  checks and the fail-closed online revocation check, and does not require, read or create
  a pin. `Ca` mode is only selected explicitly by the user/configuration; a missing chain
  or offline revocation check fails closed and never prompts for or falls back to a pin.
- **Pin is authoritative:** in `Pinned` mode only the exact stored SHA-256 leaf fingerprint
  is accepted. A pin mismatch, expired certificate or changed certificate fails before
  request bytes; the client does not try CA validation as a fallback and never replaces the
  pin from the server. In `Ca` mode a stored pin (if any) is not consulted and CA validation
  is authoritative.
- **Mode transitions are explicit:** switching `Pinned` to `Ca` requires an explicit user
  action that clears the pin and records `Ca`; switching `Ca` to `Pinned` requires entering a
  pin explicitly. A failed pinned check never offers CA fallback; a failed CA check never
  offers pin fallback. Passing `--pin` with a new owner-provided fingerprint explicitly
  replaces the saved pin for that `host:loginport`; other configuration that disagrees with
  the stored record fails closed and asks for an explicit reset. Changing host or port is a
  different record and never inherits the old trust.
- **Tests:** first-connect `Pinned` (no record) rejects request bytes, accepts only the
  owner-provided matching fingerprint, stores the pin, and succeeds on a fresh handshake;
  first-connect `Ca` with an explicit `Ca` setting and trusted chain succeeds without a pin
  and never creates one; no trust mode or failed validation fails closed; mode transitions
  in both directions work only explicitly; pinned mismatch/expired/renewed certificate never
  falls back to CA; a pin for another port is not used; tampered or missing pin store fails
  closed.

### Loopback trusted path

The unencrypted loopback path exists only for single player: the client starts its own server
with `--allow-loopback-trusted` and connects without a login. A client that connects to a
server someone else started always logs in, even on the same computer.

- Server option validation rejects enabling the trusted loopback path when any game or
  login listener binds a non-loopback address, and a non-loopback listener always requires
  TLS and tokens.
- The client selects the trusted path only when single player sets it; no wire
  message, address string or option from a remote peer enables it.
- A test starts a non-loopback listener with the loopback option and expects validation to
  fail; another test proves a loopback client cannot obtain trusted claims from a
  non-loopback listener.

### Messages and sequence

New messages use explicit, fixed message ids in the unused range after the existing admin
messages: `LoginHello = 117`, `LoginResult = 118`, `AccountActionAuthenticate = 119`,
`AccountActionAuthenticated = 120`. `LoginPurpose` is a field enum, not a message id. The
existing `AccountActionResult = 114` and the network admin messages
`AdminCommandRequest = 115` / `AdminCommandResult = 116` are not renumbered or moved. Those
admin messages are sent by an authenticated client on the secure game connection and routed
through the existing `IAdminService` authorization and audit; `IAdminService` remains a
local host seam as well. The login endpoint rejects admin messages by purpose, and this
design does not change admin authorization, audit or command behavior.

- `LoginPurpose`: byte enum `SignIn = 0`, `AccountAction = 1`, `Recovery = 2`.
- `LoginHello(ProtocolVersion Version, ContentHash ContractHash, string ClientVersion,
  LoginPurpose Purpose)`: first message on every TLS connection. The server checks version,
  contract hash and purpose; a mismatch is answered with `ProtocolError` before reading
  credentials or allocating account work. A message not allowed for the connection's
  purpose is refused the same way.
- `Authenticate(Username, Password, ClientNonce)`: keeps its wire type and `ClientNonce`;
  used only with purpose `SignIn`. `ClientNonce` is echoed in `LoginResult` for request
  correlation. A successful `SignIn` always returns a connect token; an account action does
  not use this message.
- `LoginResult(ushort ErrorCode, Guid AccountId, Guid ClientNonce,
  ReadOnlyMemory<byte> ConnectToken, ReadOnlyMemory<byte> ClientToServerRootKey,
  ReadOnlyMemory<byte> ServerToClientRootKey, string GameHost, ushort GamePort)`: result of
  `SignIn`. The token and both 32-byte root keys are present only on success. `ToString`
  returns only `LoginResult(ErrorCode=...)` and never prints the token, root keys, account
  id or host.
- `AccountActionAuthenticate(Username, Password, ClientNonce)`: credentials for purpose
  `AccountAction` (password change or account delete). It issues no connect token, returns
  no root keys and consumes no token quota; it uses the password attempt limits. Its
  response is `AccountActionAuthenticated(ushort ErrorCode, Guid AccountId,
  Guid ClientNonce)`. Credentials are never trusted from a character/account id field; the
  account is the one authenticated on this connection.
- `ChangePassword` and `DeleteAccount` are sent only after `AccountActionAuthenticated`
  succeeded on the same connection.

Moved to the login endpoint without changing their meaning or safety rules:

- `Register` / `RegisterResult` (recovery code shown once)
- `RequestPasswordReset` / `PasswordResetRequested`
- `ResetPassword`
- `DeleteAccountWithToken`
- `ChangePassword` and `DeleteAccount` (on a purpose `AccountAction` connection as above)

Removed from the game connection contract path: all of the above, `LoginHello`,
`LoginResult`, `AccountActionAuthenticate`, `AccountActionAuthenticated` and
`Authenticate`. The game handshake rejects them if sent. Existing message ids stay stable
and are not reused.

#### Login message encoding and bounds

All fields use the existing generated `WireContract` encoding: little-endian integers,
`Guid` as its 16 bytes (`ToByteArray` order), `string` as a `u16` UTF-8 byte length followed
by UTF-8, and `ReadOnlyMemory<byte>` as a `u32` length followed by bytes. Field order is
exactly the declaration order above. Every login message implements `IBoundedMessage` with
limits in `MessageLimits`, checked on write (`ProtocolEncodeException`) and, on read, after
the generic `WireContract.TryRead` checks the message; the generic `WireReader` still runs
first and can allocate strings up to 4 KiB and byte blocks up to 1 MiB. E05-03 therefore
adds a login-message pre-read bound check in the message read path: validate the fixed
length prefixes and total frame against the table limits before `WireReader` allocates
any string or byte block, so an over-limit login frame fails without allocating over-bound
fields. Non-login messages keep the existing wire maxima. Protocol checks (version, contract
hash, purpose, success/failure field consistency) are separate and run before credentials.

| Message | Field order and encoding | Limit |
|---|---|---|
| `LoginHello` | Version (`u16` Major, `u16` Minor), ContractHash (32 bytes), ClientVersion (`u16` + UTF-8), Purpose (`u8`) | ClientVersion at most 64 UTF-8 bytes; Purpose one of 0..2; frame at most 103 bytes; checked before any credential read |
| `Authenticate` | Username (`u16` + UTF-8), Password (`u16` + UTF-8), ClientNonce (16 bytes) | Username at most 80 UTF-8 bytes, password at most 512 UTF-8 bytes; `ToString` names the type only |
| `AccountActionAuthenticate` | Same fields and bounds as `Authenticate` | Same as `Authenticate`; valid only on purpose `AccountAction` |
| `AccountActionAuthenticated` | ErrorCode (`u16`), AccountId (16 bytes), ClientNonce (16 bytes) | Exactly 34 bytes; on error AccountId is `Guid.Empty`, ClientNonce echoes the request |
| `LoginResult` | ErrorCode (`u16`), AccountId (16 bytes), ClientNonce (16 bytes), ConnectToken (`u32` + bytes), ClientToServerRootKey (`u32` + bytes), ServerToClientRootKey (`u32` + bytes), GameHost (`u16` + UTF-8), GamePort (`u16`) | ConnectToken 0 or 147/151 bytes (never over 160); each root key 0 or exactly 32 bytes; GameHost 0 or at most 253 UTF-8 bytes; encoded message at most 560 bytes. On non-zero ErrorCode: AccountId `Guid.Empty`, token and both root keys zero-length, GameHost empty, GamePort 0. On success: token and both root keys present, GameHost non-empty and a valid configured public endpoint, GamePort 1..65535 |
| `Register` | Username, Password, InviteCode (`u16` + UTF-8 each) | Username at most 80 UTF-8 bytes, password at most 512, invite code at most 256; `ToString` names the type only |
| `RegisterResult` | ErrorCode (`u16`), RecoveryCode (`u16` + UTF-8) | RecoveryCode at most 64 UTF-8 bytes; `ToString` prints ErrorCode only |
| `RequestPasswordReset` | Username, RecoveryCode (`u16` + UTF-8 each) | Username at most 80 UTF-8 bytes, recovery code at most 64; `ToString` names the type only |
| `PasswordResetRequested` | ErrorCode (`u16`), ResetToken, NewRecoveryCode (`u16` + UTF-8 each) | ResetToken at most 128 UTF-8 bytes; NewRecoveryCode at most 64; `ToString` prints ErrorCode only |
| `ResetPassword` | Username, ResetToken, NewPassword (`u16` + UTF-8 each) | Username at most 80 UTF-8 bytes, ResetToken at most 128, NewPassword at most 512; `ToString` names the type only |
| `ChangePassword` | CurrentPassword, NewPassword (`u16` + UTF-8 each) | Each at most 512 UTF-8 bytes; `ToString` names the type only |
| `DeleteAccount` | Password (`u16` + UTF-8) | At most 512 UTF-8 bytes; `ToString` names the type only |
| `DeleteAccountWithToken` | Username, ResetToken (`u16` + UTF-8 each) | Username at most 80 UTF-8 bytes, ResetToken at most 128; `ToString` names the type only |
| `AccountActionResult` | ErrorCode (`u16`) | Exactly 2 bytes; `ToString` prints ErrorCode only |

`LoginResult` carries the connect token and both root keys only inside TLS. The UDP token
request carries the header and encrypted private part, never the clear root keys. The game
server decrypts the private part and uses the keys there, so a client cannot substitute
different keys. The login contract types, their bounds and the new message ids are part of
the one contract change in E05-03; `NetworkContract.Hash` changes once and client, server
and login endpoint must match. Tests update the contract golden hash, add golden-byte tests
for every login message (success and failure), check each bound boundary, check `ToString`
redaction and fuzz the readers with random and truncated bytes.

```mermaid
sequenceDiagram
    participant C as Client
    participant L as Login endpoint, TLS
    C->>L: TLS handshake (CA or pinned fingerprint)
    C->>L: LoginHello(version, contract hash, purpose)
    alt sign up or recover
        C->>L: Register or recovery message
        L->>L: check mode, limits, existing recovery rules
        L-->>C: RegisterResult or PasswordResetRequested or AccountActionResult
    else sign in
        C->>L: Authenticate(name, password, client nonce)
        L->>L: Argon2 verify, attempt limits, post-auth account version
        L->>L: make connect token for account and canonical client address
        L-->>C: LoginResult(token, root keys, game host and port)
    else change password or delete account
        C->>L: AccountActionAuthenticate(name, password, client nonce)
        L->>L: Argon2 verify, limits, active status check
        L-->>C: AccountActionAuthenticated(error, account id, client nonce)
        C->>L: ChangePassword or DeleteAccount
        L-->>C: AccountActionResult
    end
    Note over C,L: Connection closes; credentials never go over UDP
```

`LoginResult` returns the token, both root keys and `GameHost`/`GamePort` from the server's
configured public game endpoint. If sign-in fails, `ErrorCode` is non-zero and no token,
root key or address is returned. Unknown account and wrong password keep one answer and
equal work, as today. Startup validation of the configured `GameHost`/`GamePort` checks
syntax/configuration only: non-empty valid DNS name or IP literal (canonicalised), port
1..65535, and that the value equals the configured public game endpoint (never derived from
a request or a forwarded header). Reachability, firewalls and NAT port forwarding are
operational concerns, not startup-verifiable; a test covers invalid host/port syntax while
the deployment guide covers reachability.

### Login endpoint limits

These limits are defaults and validated configuration, added around the existing
`AuthenticationService`, `RegistrationService` and `AccountRecoveryService` limits. Every
per-IP limit and limit key uses the [canonical client address](#canonical-client-address)
described below, not a raw address string; the login endpoint must observe the same
address family and address as the UDP game path (the same process opens both sinks; no TCP
reverse proxy or terminator in front of login is supported in state version 1, because the
proxy's address would become the bound address).

| Limit | Default | Purpose |
|---|---|---|
| Concurrent TLS connections | 64 | Bound TLS and memory work |
| TLS handshake timeout | 5 s | Drop slow handshakes |
| Request timeout per connection | 10 s | Drop silent clients |
| Connections per canonical IP | 30 per minute | Slow TLS floods from one address |
| Token issuance (sign-in only) | 20 per minute per account, 60 per minute per canonical IP | Stop token spam after a valid login; account-action and recovery connections do not consume token quota |
| Pending/unexpired tokens per account | 8 | Bound one account's token-history use |
| Password attempts | Existing: 10/min name, 30/min canonical IP | Keep credential stuffing limited |
| Sign-up | Existing: 10/min canonical IP, 30/min server | Keep mode limits unchanged |
| Argon2 concurrency | Existing `PasswordHashingOptions.MaxConcurrentHashes` | Cap CPU per login |

Passwords, connect tokens, root keys, recovery codes, reset tokens and invite codes never
appear in logs, traces, metrics labels or exception text. Traces record only stable codes
and categories. The login endpoint checks the connection's `LoginPurpose` before any
credential work and rejects a message from another purpose with `ProtocolError`; token
issuance and token quota apply only to successful `SignIn`.

## Connect token

The login endpoint issues a short-lived token. The game server accepts it once and uses its
root keys to derive this connection's traffic keys.

### Contents and canonical encoding

The token is a versioned, compact binary value: no fixed 2 KiB padding. Version 1 is
exactly 147 bytes for an IPv4 bound address or 151 bytes for an IPv6 `/64` bound address.
All multi-byte integers are little-endian. A parser checks the version, exact total length
and key id before any decryption; lengths other than those two are refused.

**Clear header (38 bytes; also the AEAD associated data for the encrypted private part):**

| Order | Field | Size | Encoding and notes |
|---|---|---|---|
| 1 | Version | 1 byte | `1` |
| 2 | Token key id | 1 byte | Selects the current or retained previous server token key |
| 3 | Expires at | 8 bytes | `u64` Unix milliseconds since 1970-01-01T00:00:00Z; server checks its own clock |
| 4 | Token nonce | 12 bytes | Random AES-GCM nonce for the private part |
| 5 | Token id | 16 bytes | Random identity for single-use history; not a `Guid` generated by `Guid.NewGuid` |

**Encrypted private part** (AES-256-GCM under a per-token derived key, 16-byte tag appended;
not readable by players or observers). The plaintext field order is fixed and canonical:

| Order | Field | Size | Encoding and notes |
|---|---|---|---|
| 1 | Account id | 16 bytes | `AccountRecord.Id` bytes |
| 2 | Credential version | 8 bytes | `i64` little-endian `AccountRecord.Version` at login, after rehash |
| 3 | Client address family | 1 byte | `1` IPv4, `2` IPv6 `/64` |
| 4 | Bound client address | 4 or 8 bytes | Canonical address: 4 bytes for IPv4, first 8 bytes (`/64`) for IPv6 |
| 5 | Client to server root key | 32 bytes | Random, independent per token |
| 6 | Server to client root key | 32 bytes | Random, independent per token |

The plaintext is 93 bytes for IPv4 or 97 bytes for IPv6 `/64`; with the 16-byte tag the
encrypted part is 109 or 113 bytes. The family byte must agree with the address byte count
and the total token length; any mismatch fails authentication or parsing before use.

**Per-token encryption key.** The long-lived token key is never used directly for AES-GCM
with a random nonce. For each token:

- `tokenEncryptionKey = HKDF-SHA256(ikm = tokenKey[keyId], salt = tokenNonce || tokenId
  (12 + 16 bytes, in that order), info = ASCII "CryBits/1/token-encrypt", output = 32 bytes)`
- AES-256-GCM uses `tokenEncryptionKey` with the 12-byte `tokenNonce` and 16-byte tag.
  Each derived key encrypts exactly one token; the token key is used only for HKDF, so there
  is no per-key random-nonce invocation cap to track.

**AAD for token encryption:** ASCII domain `"CryBits/1/connect-token"` (no terminator)
followed by the exact 38 header bytes in the order above. Changing any header byte fails
authentication.

The login response also carries the two 32-byte root keys in clear (inside the TLS
connection) so the client can run the key derivation; see `LoginResult` above. They never
travel over UDP.

### Lifetime, single use and address binding

- **Lifetime:** `MaxConnectTokenLifetime = 60 s` by default, configured range 5..300 s.
  Issuance sets `expiresAt = issuedAtUtcMs + MaxConnectTokenLifetime`; the game server
  refuses a token whose `expiresAt` is beyond `nowUtcMs + MaxConnectTokenLifetime` and
  refuses an already expired token (`expiresAt <= nowUtcMs`). The same constant bounds key
  retention and the restart floor.
- **Restart floor:** the server records its start wall-clock time `serverStartUtcMs` and
  refuses a token with `expiresAt - MaxConnectTokenLifetime <= serverStartUtcMs` (no token
  that could have been issued before start is accepted, even if clocks are close). Clients
  asking later simply log in again.
- **Clock rollback and expiry:** expiry is checked against the injected `TimeProvider`
  clamped to a monotonic high-water wall clock kept since process start. A wall-clock
  rollback can only refuse tokens, never extend one: while the wall clock is below the
  high-water value the server fails closed for expiry decisions, and key-retention,
  pending-handshake and session deadlines use the monotonic `IServerClock`. A token's
  effective expiry is the earlier of its wall-clock expiry and the process deadline.
- **Single use:** the game server keeps a token history keyed by `tokenId` with state
  `Pending`, `Consumed` or `Expired`. State transitions happen under the history lock and
  are atomic. The first valid request from the token's canonical bound address creates a
  `Pending` entry bound to the UDP source `IP:port` and 8-byte client salt; there is exactly
  one pending owner. Once `Pending` is established, a request from a different endpoint or
  salt is ignored and never displaces or inspects the owner's pending entry. A retransmit
  from the owner's same endpoint and salt receives the cached `TokenChallenge` bytes
  verbatim (see [Handshake records](#handshake-records)); this never encrypts new
  plaintext under an already-used key/nonce. Accepting a valid `TokenResponse` atomically
  changes `Pending` to `Consumed` and has exactly one consumer: a concurrent or later second
  response, from the owner or anyone else, is rejected and its handshake keys are zeroed.
  A `Consumed` entry admits nothing. An expired pending entry is ignored.
- **Pending squatting:** before a `Pending` entry exists, any source from the same canonical
  bound address can race the legitimate client and, if its valid `TokenRequest` arrives
  first, becomes the sole `Pending` owner for its source `IP:port` and salt. The legitimate
  client's later request from a different port or salt is then ignored, so the attacker can
  cause a bounded denial of service until the pending entry expires (at most the configured
  token lifetime); the attacker cannot complete the handshake without the root keys, so it
  is not a hijack, cannot trigger a new challenge, and cannot make the server encrypt new
  plaintext under a used key/nonce. The attacker's pending entry is removed at token expiry
  and a fresh login issues a new token.
- **Token-history filling:** `IssueToken` refuses a new token when the history is full,
  when the per-account pending/unexpired cap (8) is reached, or when issuance quotas are
  exceeded. A full history never evicts an unexpired entry, so an authenticated account
  cannot push another player's pending entry out; it can only deny new issuance until
  entries expire (at most `MaxConnectTokenLifetime`), bounded by the issuance rate limits.
  History pressure logs a stable category, never token ids.
- **Address binding:** the first UDP request must come from the client address the login
  endpoint observed, after the same canonicalisation used by the login limits. A token
  presented from another canonical address is ignored. The source UDP port is not fixed
  at login; it is bound to the single pending owner on first use.
- **History bounds:** default 4096 unexpired entries (configuration, at least
  `4 * MaxSessions`). Entries are removed after their token expiry (by monotonic deadline,
  not wall-clock rollback).

### Canonical client address

One helper normalises every address used for token binding, per-IP login limits, pending
handshake caps and token-history per-address counters, so all of them see the same value:

- IPv4 stays exact: family byte `1` and its 4 bytes.
- An IPv4-mapped IPv6 address (`::ffff:a.b.c.d`) is converted to the IPv4 address and
  treated as IPv4.
- A native IPv6 address is masked to its `/64`: the first 8 bytes, with the host bits
  zero; family byte `2` and those 8 bytes. Temporary addresses on the same `/64` are
  accepted intentionally.
- IPv4-mapped handling happens before family selection so a mapped address cannot bypass
  an IPv4 limit or bind as IPv6.

The login endpoint and the UDP listener must observe the same address family and address.
Both sockets are opened by the same server process; a TCP proxy, load balancer or NAT that
changes the source address breaks binding (the token is bound to the address the login
socket saw, not the game socket's address) and is not supported in state version 1.

**Residual risk:** clients behind carrier-grade NAT share an IPv4 address, and one host or
local network may share an IPv6 `/64`. Binding and per-address limits cannot tell those
clients apart; the short lifetime, single use and encrypted challenge bound the exposure.
An attacker on the same CGNAT or `/64` is treated as sharing an address in the threat
table.

### Token key lifecycle

- **Server start (and restart):** the process always generates a fresh 32-byte token key
  with the OS RNG (`RandomNumberGenerator.Fill`) and starts with no previous key. A restart
  never loads, reuses or retains the previous process's key; an old token fails decryption.
  The restart floor is defense in depth and is kept. The key lives only in process memory,
  is never written to disk and is never sent to a client.
- **Operator rotation (in-process only):** an operator action generates a new key with the
  next key id and makes it current; the immediately previous key stays in memory and is
  accepted for tokens carrying its id for at most `MaxConnectTokenLifetime` from the
  rotation instant, then is zeroed and dropped. At most two keys exist. A second rotation
  before the previous key expires zeroes the older key immediately; tokens under it then
  fail, which the operator is told. Rotation never changes the restart rule.
- **No shared login service:** state version 1's login endpoint runs inside the same
  `CryBits.Server` process as the game listener and uses the same key ring; there is no
  configuration to share a key file with a separate login service, no endpoint that accepts
  externally issued tokens, and no cross-process key handoff. If a future version separates
  them, that is a new design with its own key-distribution and compromise considerations.
- **Key zeroisation:** on shutdown or key drop the token key bytes are zeroed with
  `CryptographicOperations.ZeroMemory`. Handshake keys are zeroed when a pending handshake
  ends, fails or is refused; packet keys are zeroed when a session closes.

### Key derivation

Both sides derive separate keys from the token root keys, the client salt and the server
nonce. Only HKDF-SHA256 (`HKDF.DeriveKey`) is used.

- Client salt: 8 random bytes generated by the client for each connection attempt.
- Server nonce: 8 random bytes generated by the server for each pending handshake.
- HKDF salt input is the exact concatenation `clientSalt || serverNonce` (8 + 8 = 16 bytes,
  client salt first, server nonce second).
- HKDF input key is the token's direction root key (32 bytes).
- HKDF info is the ASCII label below, no NUL terminator, output 32 bytes.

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

### Handshake records

Handshake records run on the reliable ordered control channel before any game frame. Each
record has a type byte, version, header fields and AEAD ciphertext. AAD is the whole clear
header of that record; the 12-byte nonce is four zero bytes plus the 8-byte little-endian
handshake sequence.

**Sequences.** Each direction has its own 64-bit handshake sequence counter, starting at 0
for the first encrypted record in that direction (`TokenChallenge` for s2c, `TokenResponse`
for c2s). The clear `TokenRequest` is not AEAD-protected and consumes no sequence. A sender
uses a sequence once and increments only after the record is framed; a receiver expects
exactly the next sequence per direction (strict in-order, no window) and increments only
after the tag verifies. A failed tag never advances the expected sequence. Handshake
sequences never wrap: the handshake has a fixed record set, so any sequence beyond the
expected one is a violation.

**Retransmission and replay rule.** LiteNetLib may retransmit reliable records
byte-for-byte. Senders cache the exact serialized record bytes they generated for each
handshake record and resend those exact bytes; a sender never generates a second distinct
plaintext under an already-used handshake key and nonce. A receiver applies one coherent
rule per direction:

- A record with the expected next sequence is verified and, on valid tag, accepted once and
  the expected sequence advances.
- An already-accepted record whose bytes are byte-for-byte identical to the accepted cached
  record is a transport retransmission: it is recognized without advancing the sequence and
  without accepting any new state. The server acknowledges an exact duplicate
  `TokenResponse` after consumption by ignoring it (the consumed entry stays consumed); a
  client that receives an exact duplicate cached `TokenChallenge` resends its exact cached
  `TokenResponse` if it already produced one, without generating new bytes or consuming a
  new sequence.
- Any other old/used sequence record, any different bytes at a used sequence (including new
  plaintext encrypted under a reused key/nonce), and any future/out-of-order sequence are
  rejected silently as replay; no state changes and handshake keys remain unchanged.

The server's cached `TokenChallenge` is delivered verbatim to the owner's retransmitted
`TokenRequest`. The server accepts the first valid `TokenResponse` atomically as the sole
consumer; its exact cached duplicate is ignored and any different second response is
rejected.

1. **Client → server TokenRequest** (clear): token header, encrypted private part, 8-byte
   client salt. Retransmitted by the reliable transport. It contains no password and no
   clear root keys.
2. **Server checks** in this order: length/version bounds; expiry and restart floor; key
   selected by key id (current or retained previous); decrypt with the per-token key; parse
   and check family/address length consistency; canonical bound address; history state,
   single pending owner and source endpoint/salt; then off-tick in the session handshake the
   account status and credential version and `AccountSessionGate` publication. Invalid
   input is dropped silently.
3. **Server → client TokenChallenge**: header with token id, server nonce and handshake
   sequence; body encrypted with `handshake-s2c` and a fixed record marker. It proves the
   server holds the token key and names the server nonce. If the server is full or refuses,
   it closes the connection without detail. While pending, the exact record bytes are
   cached for retransmits.
4. **Client verifies** the challenge with `handshake-s2c`, derives all four keys, and sends
   **TokenResponse** encrypted with `handshake-c2s` at c2s sequence 0 (header echoes token
   id and server nonce). The client records the packet keys only after the challenge
   verifies.
5. **Server verifies** the response; under the history lock it atomically changes
   `Pending` to `Consumed` (one consumer), installs the packet keys and, under
   `AccountSessionGate.TryEstablish(accountId, tokenCredentialVersion, publish)`, publishes
   the session identity; if the gate refuses because a credential change superseded the
   version, the token is refused and the connection closes. The client installs the packet
   keys after sending the response. Because both records and the first game frame use the
   same reliable ordered control channel, the server sees TokenResponse before the
   encrypted `ClientHello`.

Handshake failures drop the packet or close the connection. They never return a different
error that tells an attacker which check failed. Pending handshakes are bounded separately
from accepted sessions; see [Denial of service and abuse limits](#denial-of-service-and-abuse-limits).

## Encrypted game connection

### Where encryption sits

Encryption is a wrapper around the payload of an established transport session, inside
`CryBits.Networking`, not a LiteNetLib `PacketLayerBase`.

- `UdpTransportClient.ConnectAsync` receives the connect token, runs the token handshake,
  and returns a secure `ISessionChannel`.
- `UdpTransportListener` accepts the LiteNetLib peer, runs the token handshake before
  handing the session to `SessionManager`, and returns a secure `ISessionChannel` with
  verified `ConnectTokenClaims` (account id, credential version, token id, canonical bound
  address).
- The wrapper encrypts every payload given to `SendAsync` and decrypts every payload before
  `ReceiveAsync` returns it. The upper layers keep using `FrameCodec`, channels and message
  contracts unchanged.

A non-loopback listener only accepts secure sessions; there is no plaintext transport
option. The loopback trusted path described above is local-only.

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

#### Sender counter and limits

There is **one shared per-direction send state and counter** for the whole connection, used
for every `ChannelKind` and channel queue. The channel is not part of the nonce or counter
space: it travels only in the AAD. `SendAsync` can be called concurrently from any channel,
so sequence allocation is part of the same critical section as the limits and key use:

- The one shared per-direction send state (guarded by a lock or atomic operations) reserves
  the next 64-bit sequence and accounts the per-direction frame and byte budget before any
  encryption happens. No two concurrent sends on any channel may reserve the same sequence
  or nonce.
- The frame limit (`2^32` per direction per key, summed over all channels), byte limit
  (`2^40` per direction per key, summed over all channels) and key-age limit (24 h, from the
  monotonic clock, per direction) are checked in that reservation step, before encryption or
  enqueue. Reaching or exceeding one closes the session with `ProtocolViolation` (or the
  key-rotation close reason) and refuses the send.
- If encryption or enqueue fails after reservation, the reserved sequence is burned and
  never reused; the session is closed if it cannot be safely continued. Sequence values are
  never reused and `ulong.MaxValue` is never emitted.
- On close, all derived keys are zeroed with `CryptographicOperations.ZeroMemory` under the
  same guard that prevents further sends, and the send/receive state is discarded.
- A concurrent-send test starts many parallel `SendAsync` calls across all channels and
  proves every emitted record has a globally unique sequence and nonce per direction, every
  record decrypts with the channel in its AAD, the shared counters advance exactly once per
  record, and the per-direction frame/byte/age limits refuse at the exact boundary.

### Replay window

Each receive direction keeps, for each channel, a 64-bit highest accepted sequence and a
512-bit received bitmap. One shared window would drop a reliable record that a few hundred
unreliable ones overtook, after LiteNetLib had already acknowledged it.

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
| Session key age | 24 hours (monotonic clock) | Same |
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
- **Server restarts:** the token key and token history live in memory. After restart, the
  process generates a fresh token key and retains no previous key, so old tokens fail
  decryption; the restart floor (`expiresAt - MaxConnectTokenLifetime <= serverStartUtcMs`)
  refuses any token that could have been issued before start. Old sessions drop; clients
  reconnect with fresh logins. Saved characters come from the normal save path.
- **Multiple sessions:** one account may have several sessions (for different characters),
  as today. Every successful sign-in issues a distinct single-use token. The existing
  character claim still prevents two sessions using one character. A token is never usable
  twice.
- **Account security changes:** password change, password reset, recovery-code use, admin
  reset, disable or delete bumps the account credential version and calls the existing
  `IAccountSessionTerminator` so active sessions close with `AccountSecurityChanged`.
  "Admin reset" means the credential-change path: it bumps the version and ends sessions
  exactly like a player password reset; there is no admin action that changes credentials
  without the version bump. Tokens carry the version they were issued for; the game server
  checks it against the account before admitting character access. Old tokens then fail even
  if still unexpired.
- **Atomic publication against credential changes:** sign-in uses the account record
  returned after authentication, including any password rehash, and verifies
  `AccountStatusPolicy.IsActive(account.Status)` before issuing; the token carries that
  post-authentication `AccountRecord.Version`. Issuance does not add a separate gate query;
  it writes that version into the token. The authoritative race enforcement is at acceptance:
  the game server publishes the session identity only through
  `AccountSessionGate.TryEstablish(accountId, tokenCredentialVersion, publish)` under the
  same lock that a credential change uses via `Terminate`. If a credential change committed a
  newer version before acceptance (including one racing the login after authentication),
  `TryEstablish` returns false and the connection is refused. No read-only gate query is
  required in state version 1. A test races a password change against token acceptance and
  requires exactly one outcome: either the old version is refused, or the session is
  published and immediately terminated by the change; it must never survive with an old
  credential version.
- **Revoking tokens:** there is no per-token revocation list. Short lifetime, single use,
  credential-version checks, session termination on change, key rotation on restart and
  account disable cover revocation. An operator emergency is a server restart or an account
  credential action.
- **Account action path:** `ChangePassword` and `DeleteAccount` authenticate on a
  `LoginPurpose.AccountAction` connection, which never issues a token, never returns root
  keys and does not consume token issuance quota. A password change from this path still
  bumps the version and terminates sessions, so subsequent token acceptance is refused.

## Denial of service and abuse limits

- **Before a token is proven:** pending handshakes are limited separately from accepted
  sessions (the lower of `MaxPendingSecureHandshakes = 512` and `MaxSessions`, over and above
  the `MaxSessions` player slots; at most 2 per canonical address) and do not take player
  slots. A connection that sends a message larger than any handshake record is closed, and a
  silent one times out in 5 seconds. A bad token gets no reply. A player slot is checked
  again once the handshake succeeds. LiteNetLib accepts the UDP connection before our token
  exchange without an address-validation cookie, so forged source addresses can fill the
  pending pool and block new joins until those pending entries time out (existing players
  keep their slots). Stopping source-address spoofing requires a stateless address cookie or
  a firewall/scrubbing layer in front of the server.
- **Login connections:** at most 4 open at once from one address, within the total of 64.
- **After a token is proven:** existing `MaxSessions`, per-channel send queues, inbound
  capacity and command rate limits apply. A session whose token is refused or whose address
  does not match is never handed to `SessionManager`.
- **Login endpoint:** the limits in the login table above, plus the existing Argon2
  concurrency cap and generic failure answers. Unknown accounts do dummy hash work, so
  account existence is not observable by timing. Account-action and recovery flows do not
  consume token issuance quotas.
- **Volumetric floods and on-path drops:** a server or host without a scrubbing/firewall
  layer cannot stop a saturated link; these limits bound server CPU, memory and session
  amplification.

### What a server owner can expect

Tested on one computer, so this shows the limits work, not how much traffic a host can take.

| Attack or bad link | What happens | Test |
|---|---|---|
| Loss 2.5 %, 20 % duplicates, 30 % reordered, and all together | Two players finish the slice, restart and return | `OnlineTwoPlayerTests` (seeded; a failure prints the seed) |
| Connections that never show a token | They take no player slot (pending pool is `MaxSessions` extra, 2 per address); spoofed source addresses can still fill the pending pool and need a firewall or address cookie | `UdpSecurityTests` |
| A large message before the token | The connection is closed | `UdpSecurityTests` |
| One address opening many sign-ins | At most 4 at once; 30 a minute | `LoginEndpointTests` |
| Many movement inputs | At most 4 per message and one step per tick | `MovementFastChannelTests` |
| A client that reads nothing | The tick and other players are not held up; it is dropped once it is about 2,300 reliable messages behind on one channel, or after LiteNetLib's silence timeout | `SnapshotTransportAndRateTests`, `UdpTransportTests` |

A flood larger than the server's network connection still needs a firewall or host that filters it.

## Implementation seams and determinism

Product code adds no wall-clock, unseeded random or id calls:

- Time: inject `TimeProvider` for wall-clock expiry, login/recovery timestamps and the
  restart floor, and use the existing monotonic `IServerClock` for pending-handshake
  timeouts, handshake deadlines, key age and history expiry. Tests inject a controllable
  `TimeProvider` and `IServerClock` to prove expiry, rollback and restart floor without
  sleeping. No `DateTime.UtcNow` in new code; token ids and nonces are random bytes, not
  `Guid.NewGuid`.
- Randomness: all salts, nonces, token ids and keys come from `RandomNumberGenerator` behind
  a small injectable byte-source seam; no `System.Random`. Production uses
  `RandomNumberGenerator.Fill`.
- Keys: the token key ring is a constructor dependency with the production random source;
  tests inject fixed keys and fixed clocks to produce golden token bytes, HKDF outputs and
  restart/rotation cases and to prove an old key is not retained after restart.
- Logging and traces: acceptance captures logs, trace output and thrown exception text and
  asserts that passwords, connect tokens, root keys, recovery codes, reset tokens and invite
  codes never appear, including on forced persistence, crypto and protocol failures.

## Threat table

| Threat | Impact | Mitigation | Residual risk |
|---|---|---|---|
| Password or code read on the game connection (today's path) | Account takeover | Login, sign-up, recovery, password change and delete use TLS only; game handshake rejects account messages; no plaintext network mode; no password on UDP | Password remains in client memory while playing; local malware/keylogger out of scope |
| Man-in-the-middle on the login connection | Credential theft, fake server | TLS with explicit client trust record per `host:loginport` (`Ca` or `Pinned`); CA chain/hostname validation and leaf checks with fail-closed `Online` revocation; pinned SHA-256 leaf fingerprint compared constant-time with no CA fallback; cert validity/EKU/key-usage/key/SAN checks; reject before request bytes; no TOFU; pin store owner-only | Player ignores a changed pin; compromised CA trust store; owner gives wrong fingerprint; local client machine compromise |
| TLS or protocol downgrade and old-client fallback | Credential theft, plaintext play, bypass | TLS 1.2 or 1.3 only on the login listener, ECDHE with AEAD where the platform allows choosing; no plaintext option; client trust mode explicit with no fallback between CA and pinned; every login starts with `LoginHello` version/contract/purpose check; contract change removes account messages from the game path and requires a token on non-loopback UDP; old clients fail closed instead of falling back | A player running an old client cannot play until updated; a compromised server binary is out of scope |
| TLS resumption, tickets or 0-RTT bypassing validation | Skipped pin check, replay of early data | `AllowTlsResume = false` on client and server `SslStream` options; no ticket cache; `SslStream` exposes no 0-RTT API and the protocol never accepts early data; full handshake and certificate callback verified per connection; tests attempt resumption and mismatched pin; client never sends request bytes early | Platform TLS implementation bugs |
| Expired, renewed or unreachable-revocation certificate | Login outage, stale identity acceptance | Server checks expiry and refuses expired pinned certificate; explicit pinned rotation before expiry; client refuses expired/changed cert until explicit pin reset; CA `Online` revocation failure fails closed; every failure blocks before credentials | Clock misconfiguration; CA/OCSP outage blocks CA logins; owner misses renewal window |
| Trust-on-first-use or pin-store tampering | First-connect MITM; pin replaced | No TOFU: a missing pin requires an out-of-band entered fingerprint matched to the presented leaf before storing; pin entry sends no request bytes; pin store is user-only, atomic and never updated by the server; mismatch blocks and asks for explicit reset; test tampered/missing store fails closed | An attacker with local write access to the player's profile can replace the pin; local machine compromise is out of scope |
| Connect token stolen or copied | Session hijack within token life | TLS in transit; configured token lifetime (default 60 s) expiry; single use; canonical address binding; encrypted server challenge; single pending owner bound to source endpoint + salt | Theft from client memory or an attacker on the same bound IPv4 `/32` or IPv6 `/64`; limited to configured lifetime and one use |
| Replayed token or old token after restart | Re-entry as another player | Consumed history never reopens; pending admits only same endpoint+salt; restart generates a fresh key and keeps no previous key; restart floor; key zeroed on drop | Pending handshake retransmit window (seconds) on the same address and salt |
| Pending-token squatting or challenge replay | Bounded denial of service until token expiry; nonce reuse | First valid request from the canonical bound address becomes the sole pending owner for source endpoint+salt; after pending is established other ports/salts are ignored and never displace it; cached challenge bytes are reused verbatim, never new plaintext under a used key/nonce; TokenResponse consumption is atomic and single-consumer; attacker lacks root keys so cannot complete the handshake | Any source port on the same canonical address can win the pre-pending race and deny that token until expiry (at most configured lifetime); fresh login recovers; address sharing residual risk below |
| Token forged by a client | Unauthorized login/session | AES-256-GCM with a per-token key derived from a server-only token key; keys derived from root keys the client cannot invent; standard HKDF only; exact token length/field validation | Server memory/key disclosure; implementation bug (tested and fuzzed) |
| Token-history filling or issuance exhaustion | Denial of new logins/tokens for valid players | Per-account outstanding cap, per-account/per-address issuance quotas, history never evicts unexpired entries, full refuses instead of dropping others, entries expire within `MaxConnectTokenLifetime`, issuance pressure logged by category | An authenticated account can delay other new token issuance up to the token lifetime under shared quotas; shared-address NAT can spend a common address quota |
| Clock rollback or expiry abuse | Extending token or session life | Expiry checked against injected wall clock clamped to monotonic high-water; rollback fails closed and can only shorten; pending/key/session deadlines use monotonic `IServerClock`; restart floor | Host clock jumps forward shorten availability; operator clock misconfiguration |
| Shared IPv6 `/64` or CGNAT address | Address-bound token and per-IP limits shared by unrelated clients | Tokens single-use and short-lived; encrypted challenge; per-account limits; canonicalisation applied consistently | Clients behind one CGNAT or `/64` can observe shared address state or exhaust shared quotas; cannot be separated without a proxy/identity layer |
| Game packet sniffing | Reading private state or chat | AES-256-GCM per direction with per-connection keys; fresh salts/nonces | Packet sizes, timing and LiteNetLib channel/ack metadata remain visible |
| Game packet tampering or injection | Cheating, forged commands/snapshots | AEAD tag over payload and AAD (channel, sequence, type); rejected before decode; tampered channel fails tag | On-path attacker can drop or delay (availability), not forge accepted state |
| Replay or reorder attack on game packets | Stale commands or snapshot replay | 64-bit per-direction sequence, 512-frame window per channel, tag checked before window update, overflow-safe test; strict in-order handshake sequences | None beyond packet drop; implementation bugs covered by boundary/overflow tests |
| Concurrent send reuses nonce or exceeds limits | Plaintext recovery, forgery, key overuse | One shared per-direction send state/counter across all `ChannelKind` values (channel only in AAD); sequence reservation is atomic with per-direction frame/byte/age checks before encrypt; failed send burns sequence; close zeroes keys under the same guard; concurrent-send test across all channels asserts globally unique sequences/nonces | Implementation bug caught by review and test |
| Cross-connection or nonce reuse | Plaintext recovery, forgery | Fresh client salt and server nonce per attempt; token single-use; per-token token-encryption key (token key only used via HKDF); separate handshake and packet HKDF labels; cached records mean no re-encryption under a used nonce | Random generator failure on platform; tests cover known vectors and restart paths |
| Unauthenticated UDP flood or spoofed source | CPU/memory/session exhaustion, amplification | Token needed before a session; pending handshake cap/timeouts; per-canonical-IP pending cap; silent drops; no response larger than request; address binding + challenge | Volumetric bandwidth DDoS and on-path drops remain |
| TLS login flood or credential stuffing | CPU exhaustion, account lockout nuisance | Concurrent connection cap, handshake/request timeouts, per-canonical-IP connection limit, existing Argon2 concurrency and attempt limits, generic timing/answers, purpose gating | Distributed credential stuffing; rate limits can slow real users under attack |
| Stolen recovery code, reset token or email | Account takeover | TLS only; recovery rules unchanged: hashed, single-use, expiring, generic email result, password reset ends sessions; rate limited; root keys/tokens never logged | Email account compromise; recovery code shown once at sign-up if copied |
| Admin or recovery flow abuse | Unauthorized reset or deletion | Existing admin authorization seam, audit and optimistic version checks stay; admin reset bumps credential version and ends sessions; `AccountSessionGate` makes acceptance atomic with changes; no secrets in results/logs | Compromise of host/admin environment; out-of-scope mail delivery |
| Session hijack by dropping a connection and racing the reconnect | Character or account access | Single-use token, character claim and save path, credential version check, atomic gate publication, address binding; reconnect must log in again | Shared account/password; stolen session keys or client malware |
| Account enumeration from login/sign-up | Discovering valid names | Existing generic credentials answer, dummy hash work, equal sign-up behavior where possible, rate limits | Sign-up name-taken rules still reveal taken names as designed; timing noise |

## Differences from netcode 1.03

Our design follows the netcode connect-token model ([netcode 1.03 standard](https://github.com/mas-bandwidth/netcode/blob/main/STANDARD.md)).
Every difference and its reason:

| Netcode 1.03 | CryBits | Why |
|---|---|---|
| Complete custom UDP protocol with its own reliability, ack, merge, ping, disconnect and packets 0-6 | LiteNetLib carries reliability/channels; encryption wraps payloads after the LiteNetLib connection and a token handshake | ADR-063 fixes LiteNetLib; do not rebuild reliability or depend on LiteNetLib internals in a global packet layer |
| XChaCha20-Poly1305 / ChaCha20-Poly1305 via libsodium; HChaCha20 key derivation | AES-256-GCM and HKDF-SHA256 from .NET (`AesGcm`, `HKDF`) | Only standard .NET cryptography allowed; no new packages; AesGcm is hardware accelerated where available |
| Fixed 2048-byte public / 1024-byte private token buffers, 1-32 server addresses, 256-byte user data | Compact versioned token (147 bytes IPv4 / 151 bytes IPv6) with account id, credential version, canonical bound address, single game endpoint and two root keys | One CryBits server process serves the game; no multi-server failover yet; smaller datagram and simpler parse |
| Token AAD = version + protocol id + expire timestamp | Token AAD = fixed domain string + version + key id + expiry + nonce + token id; per-token key derived from the server token key + nonce/id | Binds every clear header field; avoids long-lived key random-nonce AES-GCM use and scopes tokens to this server |
| Connection request packet carries token + client salt; server global sequence starts at 2^63 for pre-slot keep-alive/denied packets | Handshake records are reliable control payloads with separate HKDF handshake keys, strict in-order per-direction sequences and cached retransmit bytes; no pre-slot packet key sharing | Handshake keys have their own sequence and never overlap packet keys; repeated reliable records never reuse a key/nonce |
| Packet nonce = four zero bytes + sequence; sequence numbers start at 0 per slot, server global at 2^63 | Same nonce layout; separate 64-bit counter per direction and per connection; no global sequence; atomic reservation before encrypt | Packet keys activate only after TokenResponse, so no pre-slot packets exist under packet keys |
| Replay window guide of 256 entries | 512-frame window | Covers command/snapshot mix with higher rate and loss |
| Token lifetime set by backend; standard has no explicit key age limit | Configured token lifetime (default 60 s); explicit 2^32-frame, 1 TiB and 24 h connection key limits, then reconnect | Bounds AES-GCM use and session key lifetime; reconnect is simpler than in-band rekey |
| Backend is a separate HTTPS service and tokens are requested repeatedly by the client | Login endpoint runs inside `CryBits.Server` in the same process over TLS; reconnect logs in again with password | Engine ships one server program; no session-cookie service or extra database schema; one token key owner means no cross-service key sharing |
| Token history keyed by HMAC, pending/consumed in memory/optional durable | History keyed by token id with pending/consumed/expired in memory; never evicts unexpired entries; full refuses; single owner per pending token | Matches standard principle; fresh in-process key on restart + expiry floor handle restarts without durable storage |
| Client may have up to 32 server addresses and fail over | One game endpoint per token; no mid-session roaming; reconnect creates a new token | One server process target; keeps address binding and flow simple |
| Whole datagram encrypted, including protocol headers | Only framed payloads encrypted; LiteNetLib headers/metadata are visible; AAD binds channel | Avoids fake reliability/header encryption and LiteNetLib internals; metadata is documented residual risk |
| No account database concept in protocol | Token carries account id and credential version; password change invalidates tokens; issuance/acceptance atomic with account gate | Connects netcode token model to ADR-082 accounts and E16 recovery |

## Migration from today's code

The current handshake carries passwords and recovery messages on the UDP control channel.
The move happens in E05-03 and E16 follow-up work. Existing recovery and sign-up safety rules
must be preserved, not rewritten weaker.

| Area | Current touch point | Change |
|---|---|---|
| Login messages | `src/CryBits.Networking/Messages/SessionMessages.cs`, `MessageIds.cs`, `MessageRegistry.cs`, `MessageLimits.cs` | Add `LoginPurpose`, `LoginHello = 117`, `LoginResult = 118`, `AccountActionAuthenticate = 119`, `AccountActionAuthenticated = 120` with exact field order, bounds, `IBoundedMessage` limits, redacted `ToString`; keep existing ids stable including `AccountActionResult = 114`, `AdminCommandRequest = 115`, `AdminCommandResult = 116`; move account/recovery messages to login endpoint use |
| Message read bounds | `src/CryBits.Networking/Messages/MessageRegistry.cs`, generated readers / `src/CryBits.Contracts/Modules/Wire/WireReader.cs` seam | Add a login-message pre-read length/bound validation before `WireReader` allocates string/byte fields (generic reader currently allocates up to 4 KiB/1 MiB before `IBoundedMessage` runs); over-limit login frames fail without over-bound allocation; non-login messages keep existing wire maxima |
| Admin messages (existing, not moved) | `MessageIds.cs` 115/116, `AdminMessages.cs`, `Server/Sessions/SessionActor.cs`, `Server/Admin/AdminService.cs` | Leave network admin command messages and `IAdminService` host seam unchanged; admin commands stay on the authenticated secure game connection with existing authorization/audit; login endpoint rejects them by purpose |
| Contract hash | `src/CryBits.Networking/Versioning/NetworkContract.cs` | Contract changes once; client/server and login endpoint check it in `LoginHello`/`ClientHello`; golden hash and message golden-byte tests updated; development mismatch naming stays |
| Game handshake | `src/CryBits.Networking/Handshake/ServerHandshake.cs`, `ClientHandshake.cs`, states/actions/options | Remove `Authenticate` step and login/account messages. Token claims establish the account before `ClientHello`; after compatible `ClientHello`/`ServerHello` the server sends `AuthResult` and goes to character selection |
| Server session pipeline | `src/CryBits.Server/Sessions/SessionHandshake.cs` | Remove `AcceptAuthenticate`, register, recovery, password/delete handlers; validate token claims' account status and credential version off-tick; publish through `AccountSessionGate.TryEstablish`; keep character list/create/delete/select |
| Server session identity | `src/CryBits.Server/Sessions/SessionActor.cs`, `SessionManager.cs`, `SessionMessage.cs`, `src/CryBits.Server/Composition/ServerSessionActorFactory.cs` | Carry token claims instead of password auth result; keep existing `AccountSessionGate`/`IAccountSessionTerminator`; close on credential mismatch |
| Session close reasons | `src/CryBits.Server/Sessions/SessionCloseReason.cs`, `src/CryBits.Networking/Abstractions/TransportCloseReason.cs`, `TransportErrorCode.cs` | Add explicit close/error codes for token rejected/expired, key limit, security change without leaking which check failed |
| Secure transport | New folder `src/CryBits.Networking/Security/` | Token struct/codec/issuer/validator, token history, key ring (fresh on restart, operator rotation only), key schedule, per-token token encryption key, AesGcm envelope, replay window, token handshake with strict sequences/cached duplicates, `SecureSessionChannel` with one shared per-direction send state across all channels, atomic reservation and key zeroing; no new package |
| UDP transport | `Udp/UdpTransportListener.cs`, `UdpTransportClient.cs`, `UdpHost.cs`, `UdpSession.cs`, `UdpTransportOptions.cs` | Token handshake gating, pending caps/timeouts, per-canonical-IP pending, wrapper; token option/credential on client connect; claims exposure; loopback trusted path only when bound loopback |
| Transport contracts | `src/CryBits.Networking/Abstractions/ITransportClient.cs`, `ITransportListener.cs`, `ISessionChannel.cs`, `SendOptions.cs` | Add token credential to connect and claims to accepted secure session; loopback stays trusted and supplies local claims without TLS, local-only and refused for non-loopback listeners |
| Login endpoint | New folder `src/CryBits.Server/Login/` | `SslStream` TLS listener (`AllowTlsResume = false`), explicit certificate mode (`Ca`/`Pinned`) provider with generated certificate profile, expiry checks/rotation warnings, leaf checks and reload, TLS connection state machine with purpose gating, reuse `IAuthenticationService`, `IRegistrationService`, `IAccountRecoveryService`, token issuer and key ring, injected clock/random/key seams, canonical address helper |
| Server options/composition | `src/CryBits.Server/Options/ServerNetworkOptions.cs`, `ServerOptions.cs`, `ServerOptionsValidator.cs`, `src/CryBits.Server/Composition/ServerCompositionExtensions.cs`, `ServerRuntime.cs`, `UdpServerTransportFactory.cs` | Login host/port, explicit TLS mode and cert paths, public login host for generated cert SAN, syntax-only validation of public game endpoint host/port, pending/token limits, no plaintext option, loopback-trust validation, start/stop login listener; validate non-loopback has TLS |
| Client login and connect | `Client/Session/LiveClientSession.cs`, `SessionContracts.cs`, new client login connection, `Client/Connection/ClientConnectionFactories.cs` (`UdpClientConnectionFactory`), `ClientCompositionOptions.cs`, `LaunchOptions.cs`, `Client/Settings/ClientOptions.cs`, `ClientOptionsStore.cs` | Call TLS login endpoint with explicit trust record per canonical `host:loginport` (`LoginTrustMode` `Ca` or `Pinned`), `AllowTlsResume = false`, first-connect pin-entry flow before credentials for `Pinned`, explicit `Ca` without pin/chain validation, no CA/pin fallback, explicit mode transitions, pin store no TOFU, validation before request bytes, pass token and root keys to UDP connect; reconnect re-logs in; keep loopback local path only |
| Recovery / account actions | `RecoveryHandshakeTests.cs`, `RegistrationHandshakeTests.cs`, `OnlineHandshakeTests.cs`, `LiveClientSession` account methods | Tests and client become TLS login-endpoint flows with `LoginPurpose`; recovery code single-use/expiry, session termination, admin auth/audit unchanged |
| Existing comments | `Networking/Framing/FrameHeader.cs` says TLS protects the header | Update when encryption lands; secure payload wrapper now protects payload header |
| Snapshot budget | `src/CryBits.Networking/Snapshots/SnapshotFragmentOptions.cs` / E05-04 | Reserve 25 bytes of secure envelope plus LiteNetLib/frame headers when fitting one packet |

E16-03 recovery and E16-01 sign-up semantics must not change while their messages move:
single-use expiring recovery/reset tokens, hashed recovery codes, generic email result,
password-reset session termination, admin authorization and audit, optimistic version guards.
Only the transport moves from the UDP handshake to the TLS login endpoint. The open E16
items (client recovery UI, mail transport seam, lost-response behavior) stay with E16.

### Implementation order for E05-03

1. `CryBits.Networking/Security`: token codec/issuer/validator with canonical byte layout,
   key ring (fresh on restart, operator rotation), per-token encryption key, key schedule,
   secure envelope with atomic send reservation, replay window, handshake state machine with
   strict sequences and cached records, clock/random seams; unit/golden/fuzz tests. No
   server dependency.
2. Transport integration: secure channel over UDP and loopback test wrapper; pending caps and
   single pending owner; `UdpTransportClient` token input; `UdpTransportListener` claims
   output; close/error codes.
3. Server login endpoint: TLS listener in `CryBits.Server/Login`, explicit `Ca`/`Pinned`
   certificate provider (profile/expiry/rotation/reload), purpose gating and account-action
   path, canonical address limits, login routing to existing account services, token
   issuance tied to post-auth account version, key ring; server options and lifecycle.
4. Contract and handshake migration: add login messages and bounds with pre-read validation,
   remove password step from game handshake, move recovery/password/delete actions to TLS,
   update client login explicit trust mode/pin-entry flow, pin store and reconnect, update
   contract hash, preserve E16 behavior.
5. Abuse, limits and review: login/pending/history limits, rate limits, fuzz readers,
   packet-capture test, token replay/expiry/address/restart/credential-version tests,
   password-change/token-acceptance race test, concurrent-send test, and a second security
   review focused on attacks (per E05-03 acceptance).

### Acceptance tests for the implementation

Unit and golden (fixed inputs):

- Token codec: golden bytes for IPv4 and IPv6 `/64` tokens, exact field order and
  little-endian encoding, header/private field boundaries, unknown version/key id,
  wrong length/family mismatch, truncated/oversized input, per-token derived key golden
  vectors, decrypted key material never in `ToString` or logs.
- Token key lifecycle: restart with injected keys gives a fresh key and refuses every
  pre-restart token; operator rotation accepts the previous key only until
  `MaxConnectTokenLifetime` and then zeroes/drops it; no retained key after restart; keys
  zeroed on close/drop.
- HKDF key schedule: fixed inputs produce fixed 32-byte keys; handshake and packet keys
  differ; directions differ; changing salt or nonce changes keys; `clientSalt || serverNonce`
  order is checked against a fixed vector.
- Handshake records: per-direction sequence starts at 0, strict in-order expected next,
  failed tag does not advance, exact cached duplicate `TokenChallenge`/`TokenResponse` is
  recognized as retransmission without advancing/accepting new state, duplicate challenge
  resends identical response bytes, different bytes at a used sequence (including new
  plaintext reusing a key/nonce) and future/out-of-order records are rejected silently.
- Replay window: in-order, gaps, duplicates, old outside window, window boundary, jump by
  more than 512, near-zero and near-`ulong.MaxValue` overflow case, no advance on tag fail.
- Sender reservation: parallel `SendAsync` calls across all `ChannelKind` values share one
  per-direction counter and get globally unique sequences/nonces, every record decrypts with
  its channel in AAD, per-direction frame/byte/age limits refuse before encryption at the
  exact boundary, failed send burns the sequence, close zeroes keys and stops sends.
- Token history: pending owner same endpoint+salt retry gets exact cached challenge; an
  attacker sharing the canonical address can win the pre-pending race before the legitimate
  first request and causes bounded denial until expiry (not hijack; cannot complete without
  root keys); once pending is established another endpoint/salt is ignored and cannot
  displace the owner; atomic single-consumer TokenResponse; consumed rejected; expired
  rejected; full history refuses without eviction; per-account outstanding cap refuses;
  restart floor rejects; clock rollback cannot extend.
- Canonical address: IPv4 exact, IPv4-mapped IPv6 becomes IPv4, IPv6 masked to `/64`,
  same canonical form feeds token binding and login/pending per-IP limits.
- Login messages: golden bytes for `LoginHello = 117`, `LoginResult = 118`,
  `AccountActionAuthenticate = 119`, `AccountActionAuthenticated = 120`, `Register`,
  recovery messages; Admin 115/116 and `AccountActionResult = 114` unchanged; bound
  boundaries for every field in the bounds table; over-limit login read fails before
  over-bound allocation via the pre-read bound check; `ToString` redaction for tokens, root
  keys, passwords, recovery codes and reset tokens; fuzz readers with random/truncated
  bytes; updated contract hash golden.

Integration and attack:

- TLS login: TLS 1.2 and 1.3 (older refused), explicit `Ca`/`Pinned` validation, pin
  mismatch fails before any request bytes reach the server, generated certificate profile
  (ECDSA P-256, validity, EKU, key usage, SAN, CA=false), owner-only permissions,
  failed-permissions/failed-reload behavior, expired pinned certificate refused, renewed
  certificate rejected until explicit pin reset, rotation warning before expiry, CA
  fail-closed when online revocation is unavailable/offline, limits and generic errors,
  `AllowTlsResume = false` and resumption attempt still validates certificate, no 0-RTT,
  loopback-trusted option rejected for non-loopback listener, no password in captured
  logs/traces/exceptions.
- Client trust mode: first-connect `Pinned` pin-entry flow sends no request bytes until
  owner fingerprint matches and pin is stored, then fresh handshake succeeds; explicit `Ca`
  login without a pin validates chain/hostname/revocation; CA and pinned never fall back to
  each other; mode transitions both directions require explicit action; expired/renewed
  pinned cert and pin mismatch fail closed; no trust mode configured fails closed; public
  game endpoint invalid syntax/port fails startup validation while reachability is
  operational.
- Account flows: sign-in returns token and root keys; account-action connection changes
  password/deletes without issuing a token or consuming token quota; recovery/sign-up flows
  on purpose `Recovery`; wrong purpose rejected with `ProtocolError`.
- Atomic credential change: password change racing token acceptance never lets a session
  survive with an old credential version; admin reset bumps version and terminates;
  account disable/delete refuses; login issues token with post-rehash version and refuses
  inactive accounts.
- Full flow: log in -> token + root keys -> encrypted handshake -> character -> spawn; a
  packet capture shows no readable username, password, chat, root key or snapshot bytes;
  altered/replayed/expired/wrong-key packets are refused without closing unrelated sessions
  or logging secrets.
- Reconnect and change: network drop reconnects with new token; old token cannot reconnect;
  password change ends sessions and refuses old tokens; server restart refuses every
  pre-restart token.
- Abuse: pending handshake cap/timeouts, per-canonical-IP cap, history full, token-history
  filling bounded refusal, login concurrency caps and rate limits; fuzz token, handshake and
  secure-frame readers with random bytes.
- Pin store: missing pin requires entered fingerprint matched to presented leaf (no TOFU),
  pin entry stores nothing on mismatch/cancel, pin is authoritative per exact
  `host:loginport`, tampered or wrong pin fails closed, server cannot update pin, explicit
  reset/mode transition required, CA mode never creates a pin.
- Existing tests preserved: recovery code single-use/expiry, email generic result, admin
  authorization/audit, character claim/save recovery, sign-up modes and limits.

## Non-goals

- No new cryptography package, certificate authority, ACME client, OAuth/SSO, second factor,
  email transport, or browser login.
- No seamless mid-session roaming; no multi-server failover or load-balanced connect tokens
  yet.
- No separate remote login service, shared token-key file or cross-process key distribution
  in state version 1.
- No in-band rekey; reconnect gives new keys.
- No transport-header encryption or hiding packet sizes/timing.
- No persistent long-lived session cookies/refresh tokens in this design; reconnect logs in
  again.
- No protection against a compromised player machine, compromised server memory, or a
  network-level volumetric flood.

## Open review points

- Confirm the payload wrapper (with documented metadata leak) is acceptable instead of a
  LiteNetLib packet layer.
- Confirm the explicit key-use limits and forced reconnect (24 h / `2^32` frames / 1 TiB).
- Confirm address binding scope (IPv4 exact, IPv6 `/64`) and that version 1 has no roaming.
- The certificate choice is decided in
  [ADR-086](../decisions/0086-secure-login-and-connect-tokens.md): `Ca` and `Pinned`, a
  generated long-lived certificate when `Pinned` has none, no trust on first use.