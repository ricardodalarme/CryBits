# W5-C — Framing, Versioning, and Handshake

**Branch:** `feat/w5-c-framing-handshake` · **Worktree:** `.slim/worktrees/w5-c-framing-handshake`

## Scope

- `src/CryBits.Protocol/Framing/**`
- `src/CryBits.Protocol/Handshake/**`
- `src/CryBits.Protocol/Versioning/**`
- `src/CryBits.Protocol/Errors/**`
- `protocol/**.cbs` (handshake/auth/common schemas)
- `tests/CryBits.Protocol.Tests/Framing/**`
- `tests/CryBits.Protocol.Tests/Handshake/**`

W5-B must be merged first. Do not edit the solution, props, packages, docs, or
other projects.

## Framing

Reliable streams are byte streams; every message is framed. Datagrams use the
datagram boundary as the frame boundary.

### Stream frame

| Field | Type | Notes |
|---|---|---|
| PayloadLength | u32 | payload bytes, max 1 MiB (64 KiB for control) |
| MessageId | u16 | generated stable id |
| Flags | u8 | compressed/fragmented/responseRequired/keyframe |
| Channel | u8 | control/commands/bulk/snapshots |
| Sequence | u32 | per channel |
| Crc32C | u32 | CRC32C over the payload |
| Payload | bytes | |

### Datagram frame

Same header without `PayloadLength`; the datagram boundary supplies it.

Rules:

- Little-endian.
- Reject unknown channel, unknown message id, oversize payload, CRC mismatch,
  truncated header/payload, and trailing bytes.
- CRC32C is over the payload only; TLS protects the header.
- `IBufferWriter<byte>` writer; `ReadOnlySequence<byte>` reader.
- No allocation for the header; payload slices are views.
- `FrameSequence` per channel with monotonic `uint`; wrap is an error in v1.

API:

```csharp
public readonly record struct FrameHeader(
    uint PayloadLength, ushort MessageId, FrameFlags Flags,
    ChannelKind Channel, uint Sequence, uint Crc32C);

public static class FrameCodec
{
    public static void Write(IBufferWriter<byte> writer, in FrameHeader header,
        ReadOnlySpan<byte> payload);
    public static FrameReadResult Read(ReadOnlySequence<byte> input);
}

public readonly record struct FrameReadResult(
    bool Success, FrameHeader Header, ReadOnlySequence<byte> Payload,
    FrameError? Error);
```

## Handshake schemas

Add `.cbs` files under `protocol/`:

- `common.cbs`: `struct ProtocolVersion`, `enum ProtocolCapabilities`.
- `handshake.cbs`: `ClientHello`, `ServerHello`, `ProtocolError`.
- `auth.cbs`: `Authenticate`, `AuthResult`, `struct CharacterSummary`,
  `SelectCharacter`, `ContentManifest`, `ZoneReady`.

All files declare the same package (`crybits.protocol`). The schema hash is
computed over the merged canonical document, so moving a declaration between
files does not change it.

Required fields (exact ids are assigned append-only in the files):

- `ClientHello`: version (`ProtocolVersion`), schema_hash (`hash32`),
  client_version (`string`), content_revision (`uuid`), capabilities (`u64`).
- `ServerHello`: session_token (`uuid`), tick_rate (`u16`), snapshot_rate
  (`u16`), content_manifest_hash (`hash32`), server_tick (`u64`),
  capabilities (`u64`).
- `Authenticate`: username (`string`), password (`string`), client_nonce
  (`uuid`).
- `AuthResult`: account_id (`uuid`), characters
  (`array<CharacterSummary, 8>`), error_code (`u16`).
- `CharacterSummary` (a `struct`, embedded by value): character_id (`uuid`),
  name (`string`), class_id (`uuid`), level (`u16`).
- `SelectCharacter`: character_id (`uuid`).
- `ContentManifest`: content_revision (`uuid`), asset_count (`u32`),
  manifest_hash (`hash32`).
- `ZoneReady`: zone_id (`uuid`), content_revision (`uuid`).
- `ProtocolError`: code (`u16`), detail (`string`).

`hash32` is a 32-byte SHA-256 identity and maps to `ContentHash`; it is not a
`uuid`.  No password is ever logged. TLS is assumed to protect the transport.

### Generated code contracts consumed here

- Exceptions live in `CryBits.Protocol.Errors`
  (`ProtocolDecodeException`, `ProtocolEncodeException`, `ProtocolDecodeError`,
  `ProtocolDecodeErrorCode`). Messages and structs live in
  `CryBits.Protocol.Messages`.
- `MessageRegistry.TryRead(ushort id, ReadOnlySpan<byte> payload, out object?
  message, out ProtocolDecodeError error)` never throws for a known id with a
  malformed payload or for an unknown id; use it in the handshake and framing
  paths. The three-argument overload still throws.
- `MessageChannels.Of(ushort id)` returns the schema-declared channel as a
  `MessageChannel?` (`Control`, `Commands`, `Bulk`, `Snapshots`), or
  `null` for an unknown id. `TryGet` is available when no allocation is wanted.
- Structs are written by value with `WriteTo` and read with `ReadFrom` (a
  standalone payload) or the generated internal `ReadFromCore` (an embedded
  payload cursor).

## Versioning

```csharp
public readonly record struct ProtocolVersion(ushort Major, ushort Minor);

public enum CompatibilityResult
{
    Compatible, MajorMismatch, SchemaMismatch, MissingCapability
}

public static class ProtocolCompatibility
{
    public static CompatibilityResult Check(
        ProtocolVersion client, ProtocolVersion server,
        ContentHash clientSchemaHash, ContentHash serverSchemaHash,
        ulong requiredCapabilities, ulong clientCapabilities);
}
```

Rules:

- Major mismatch fatal.
- Schema hash mismatch fatal with a clear build-mismatch error.
- Minor mismatch allowed if the schema hash matches and required capabilities
  are present.
- Content revision mismatch is allowed; the client downloads the server's live
  revision before `ZoneReady`.

## Handshake state machine

Client states: `Connecting`, `AwaitingServerHello`, `Authenticating`,
`AwaitingAuthResult`, `SelectingCharacter`, `AwaitingContentManifest`,
`LoadingContent`, `AwaitingZoneReady`, `Active`, `Closed`.

Server states: `AwaitingClientHello`, `AwaitingAuthenticate`,
`AwaitingSelectCharacter`, `AwaitingContentAck`, `AwaitingZoneReady`, `Active`,
`Closed`.

Rules:

- Explicit transitions; invalid transition -> `ProtocolError` and close.
- Timeouts are supplied by the caller as a deadline; the state machine does not
  read the wall clock.
- The server never sends a zone snapshot before `ZoneReady`.
- The client never sends a command before `Active`.
- Authentication and character loading happen off the tick; the state machine
  only enqueues/accepts messages.
- On disconnect, the state machine moves to `Closed` exactly once.

## Errors

`ProtocolErrorCode` stable values: `BadFrame`, `UnknownMessage`, `VersionMismatch`,
`SchemaMismatch`, `AuthFailed`, `CharacterNotFound`, `ContentMismatch`,
`InvalidState`, `RateLimited`, `Timeout`, `Internal`.

## Tests

- Frame header round-trip for every channel/flags combination.
- CRC mismatch, truncated header/payload, oversize, trailing bytes, unknown
  channel/message id -> structured error.
- Datagram frame round-trip.
- Handshake happy path for client and server; every invalid transition.
- Major/schema mismatch fatal; minor mismatch with/without capability.
- Content revision mismatch allowed.
- No wall-clock access in the state machine (code inspection/test with a fake
  deadline).
- Generated handshake messages round-trip.
- No password in any log/error string.

## Integration gate

Before handshake work is considered complete, the first real `protocol/*.cbs`
build in `CryBits.Protocol` must be proven:

- `CryBits.CodeGen` (and `CryBits.Protocol.Schema`) are wired into the project
  as analyzers so the generator actually runs during the product build.
- Generated sources compile with warnings-as-errors; no `CS0436`, hidden-member,
  or nullable warning is suppressed to make the build pass.
- The `ProtocolVersion` and `CharacterSummary` structs and every `hash32` field
  round-trip through generated `WriteTo`/`ReadFrom` in `CryBits.Protocol.Tests`.

A handshake that compiles only against hand-written stand-in types does not
satisfy this package.

## Acceptance

```bash
dotnet build src/CryBits.Protocol/CryBits.Protocol.csproj -c Debug --nologo
dotnet test tests/CryBits.Protocol.Tests/CryBits.Protocol.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(protocol): add stream and datagram framing`
2. `feat(protocol): add protocol versioning and compatibility`
3. `feat(protocol): add handshake state machines`

Each body references `Refs: W5-C`.
